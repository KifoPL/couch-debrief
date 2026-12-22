using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>How a parser run ends, with cmd.exe standing in for rrrocket.</summary>
public class RrrocketTests
{
    const string Cmd = "cmd.exe";

    [Fact]
    public async Task A_failed_run_keeps_what_it_wrote_to_stderr()
    {
        if (!OperatingSystem.IsWindows()) return;
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Rrrocket.RunAsync(Cmd, ["/c", "echo replay is corrupt 1>&2 & exit 3"], TimeSpan.FromSeconds(30), default));
        Assert.Contains("exited with 3", e.Message);
        Assert.Contains("replay is corrupt", e.Message);
    }

    [Fact]
    public async Task A_good_run_returns_its_output()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var output = await Rrrocket.RunAsync(Cmd, ["/c", "echo [1,2]"], TimeSpan.FromSeconds(30), default);
        using var doc = System.Text.Json.JsonDocument.Parse(output);
        Assert.Equal(2, doc.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task A_stuck_run_is_stopped_at_the_limit()
    {
        if (!OperatingSystem.IsWindows()) return;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAsync<TimeoutException>(() =>
            Rrrocket.RunAsync(Cmd, ["/c", "ping -n 600 127.0.0.1"], TimeSpan.FromMilliseconds(500), default));
        // Far under the ten minutes it would run, and far over the half minute a busy CI runner can take to notice the limit.
        Assert.True(watch.Elapsed < TimeSpan.FromMinutes(3), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task A_cancelled_run_is_stopped_and_reports_the_cancel()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Rrrocket.RunAsync(Cmd, ["/c", "ping -n 60 127.0.0.1"], TimeSpan.FromMinutes(1), cts.Token));
    }
}
