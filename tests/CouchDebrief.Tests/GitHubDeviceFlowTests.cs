using System.Net;
using System.Net.Http;
using System.Text.Json;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.Tests;

/// <summary>GitHub's device flow against a fake github.com: the code, polling, its errors and the refresh. Never anything but the two device-flow URLs.</summary>
public class GitHubDeviceFlowTests
{
    static readonly string[] Allowed = ["https://github.com/login/device/code", "https://github.com/login/oauth/access_token"];
    static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    sealed class GitHub(params object[] replies) : HttpMessageHandler
    {
        int _next;
        public List<(string Url, string Form)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.RequestUri!.ToString(), await request.Content!.ReadAsStringAsync(ct)));
            Assert.Contains(request.RequestUri.ToString(), Allowed); // never copilot_internal or anything else
            Assert.DoesNotContain("copilot_internal", request.RequestUri.ToString());
            Assert.Equal("application/json", request.Headers.Accept.Single().MediaType);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(replies[_next++])) };
        }
    }

    static (GitHubDeviceFlow Flow, GitHub Server, List<TimeSpan> Waits) Flow(params object[] replies)
    {
        var server = new GitHub(replies);
        var waits = new List<TimeSpan>();
        var flow = new GitHubDeviceFlow(new HttpClient(server), (d, _) => { waits.Add(d); return Task.CompletedTask; }, () => Now);
        return (flow, server, waits);
    }

    static readonly DeviceCode Code = new("WDJB-MJHT", "https://github.com/login/device", TimeSpan.FromSeconds(900), "dev-123", TimeSpan.FromSeconds(5));
    static readonly object Pending = new { error = "authorization_pending" };

    [Fact]
    public async Task Asks_for_a_code_with_our_client_id()
    {
        var (flow, server, _) = Flow(new { device_code = "dev-123", user_code = "WDJB-MJHT", verification_uri = "https://github.com/login/device", expires_in = 900, interval = 5 });
        var code = await flow.RequestCodeAsync(default);
        Assert.Equal(Code, code);
        Assert.Equal(("https://github.com/login/device/code", "client_id=Iv23liNvF1ARr9mxm6Kn"), server.Seen.Single());
    }

    [Fact]
    public async Task Pending_keeps_polling_and_slow_down_adds_5_seconds()
    {
        var (flow, server, waits) = Flow(Pending, new { error = "slow_down", interval = 10 }, Pending,
            new { access_token = "ghu_abc", token_type = "bearer", expires_in = 28800, refresh_token = "ghr_def", refresh_token_expires_in = 15897600 });
        var token = await flow.AwaitApprovalAsync(Code, default);
        Assert.Equal(new CopilotToken("ghu_abc", "ghr_def", Now.AddHours(8)), token);
        Assert.Equal([5, 5, 10, 10], waits.Select(w => w.TotalSeconds));
        Assert.All(server.Seen, s => Assert.Equal("https://github.com/login/oauth/access_token", s.Url));
        Assert.Equal("client_id=Iv23liNvF1ARr9mxm6Kn&device_code=dev-123&grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code", server.Seen[0].Form);
    }

    [Fact]
    public async Task A_token_that_never_expires_has_no_refresh()
    {
        var (flow, _, _) = Flow(new { access_token = "ghu_abc", token_type = "bearer" });
        var token = await flow.AwaitApprovalAsync(Code, default);
        Assert.Equal(new CopilotToken("ghu_abc"), token);
        Assert.False(token.NeedsRefresh(Now.AddYears(1)));
    }

    [Fact]
    public async Task Polling_stops_when_the_code_runs_out()
    {
        var (flow, server, waits) = Flow(Enumerable.Repeat(Pending, 4).ToArray());
        var e = await Assert.ThrowsAsync<CopilotSignInException>(() => flow.AwaitApprovalAsync(Code with { ExpiresIn = TimeSpan.FromSeconds(20) }, default));
        Assert.Equal(CopilotState.Expired, e.State);
        Assert.Equal(4, server.Seen.Count);
        Assert.Equal(20, waits.Sum(w => w.TotalSeconds));
    }

    [Theory]
    [InlineData("expired_token", CopilotState.Expired)]
    [InlineData("access_denied", CopilotState.Denied)]
    [InlineData("device_flow_disabled", CopilotState.Failed)]
    [InlineData("incorrect_client_credentials", CopilotState.Failed)]
    [InlineData("incorrect_device_code", CopilotState.Failed)]
    public async Task GitHubs_errors_end_the_sign_in(string error, CopilotState state)
    {
        var (flow, _, _) = Flow(Pending, new { error });
        var e = await Assert.ThrowsAsync<CopilotSignInException>(() => flow.AwaitApprovalAsync(Code, default));
        Assert.Equal(state, e.State);
    }

    [Fact]
    public async Task Refreshes_without_a_client_secret()
    {
        var (flow, server, _) = Flow(new { access_token = "ghu_new", expires_in = 28800, refresh_token = "ghr_new" });
        Assert.Equal(new CopilotToken("ghu_new", "ghr_new", Now.AddHours(8)), await flow.RefreshAsync("ghr_old", default));
        Assert.Equal("client_id=Iv23liNvF1ARr9mxm6Kn&grant_type=refresh_token&refresh_token=ghr_old", server.Seen.Single().Form);
    }

    [Fact]
    public async Task A_refresh_github_turns_down_signs_the_player_out()
    {
        var (flow, _, _) = Flow(new { error = "bad_refresh_token" });
        var e = await Assert.ThrowsAsync<CopilotSignInException>(() => flow.RefreshAsync("ghr_old", default));
        Assert.Equal(CopilotState.SignedOut, e.State);
    }

    [Fact]
    public void A_token_is_refreshed_when_less_than_70_minutes_are_left()
    {
        var token = new CopilotToken("ghu", "ghr", Now.AddHours(8));
        Assert.False(token.NeedsRefresh(Now.AddHours(6)));
        Assert.True(token.NeedsRefresh(Now.AddHours(7)));
        Assert.Equal(token, CopilotToken.FromJson(token.ToJson()));
        Assert.Null(CopilotToken.FromJson("not json"));
        Assert.Null(CopilotToken.FromJson(null));
    }
}
