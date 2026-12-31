using CouchDebrief.App;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.Tests;

/// <summary>Every step of a Copilot call reads its failure the same way: starting the runtime, the login check, the session.</summary>
public class CopilotCoachTests
{
    static readonly CopilotToken Token = new("ghu_revoked");

    /// <summary>A runtime that fails at the step the test names, with the SDK's plain exception.</summary>
    sealed class FailingChat(string step, string message) : ICopilotChat
    {
        public Task<string?> LoginAsync(CancellationToken ct) =>
            step == "login" ? throw new InvalidOperationException(message) : Task.FromResult<string?>("example-player");

        public Task<string?> AskAsync(string system, string prompt, Action<string>? soFar, CancellationToken ct) =>
            step == "session" ? throw new InvalidOperationException(message) : Task.FromResult<string?>("Sit back when you're behind.");

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    static CopilotConnect Failing(string step, string message) => (_, _) =>
        step == "start" ? throw new InvalidOperationException(message) : Task.FromResult<ICopilotChat>(new FailingChat(step, message));

    [Theory]
    [InlineData("start", "Request failed: 401 Unauthorized", TakeState.BadKey)]
    [InlineData("start", "Not authenticated.", TakeState.BadKey)]
    [InlineData("session", "403 Forbidden: Copilot is disabled by your organization", TakeState.BadKey)]
    [InlineData("session", "HTTP 402 Payment Required", TakeState.UsedUp)]
    [InlineData("start", "The runtime could not be found.", TakeState.Failed)]
    public async Task A_take_reads_errors_from_start_and_session(string step, string message, TakeState expected)
    {
        var e = await Assert.ThrowsAsync<CoachTakeException>(() => CopilotCoach.AskAsync(Token, "s", "u", default, Failing(step, message)));
        Assert.Equal(expected, e.Kind);
    }

    [Theory]
    [InlineData("start", null)]
    [InlineData("session", "example-player")]
    public async Task A_turned_down_account_at_start_or_session_has_no_plan(string step, string? login)
    {
        var e = await Assert.ThrowsAsync<CopilotSignInException>(() => CopilotCoach.CheckPlanAsync(Token, default, Failing(step, "403 Forbidden")));
        Assert.Equal((CopilotState.NoPlan, login), (e.State, e.Login));
    }

    [Fact]
    public async Task Without_the_runtime_a_take_waits_for_it_instead_of_failing() =>
        Assert.Equal(TakeState.NoRuntime, (await Assert.ThrowsAsync<CoachTakeException>(() => CopilotCoach.AskAsync(Token, "s", "u", default))).Kind);

    [Fact]
    public async Task A_spent_allowance_at_the_check_still_is_a_plan() =>
        Assert.Equal("example-player", (await CopilotCoach.CheckPlanAsync(Token, default, Failing("session", "HTTP 402 Payment Required"))).Login);

    [Fact]
    public async Task Other_check_failures_stay_as_they_are() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => CopilotCoach.CheckPlanAsync(Token, default, Failing("start", "The runtime could not be found.")));

    [Fact]
    public async Task A_good_take_comes_back() =>
        Assert.Equal("Sit back when you're behind.", await CopilotCoach.AskAsync(Token, "s", "u", default, Failing("none", "")));
}
