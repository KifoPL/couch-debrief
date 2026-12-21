using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>What strangers' PCs do to the app: files held by an antivirus or a sync tool, writes cut short, busy servers.</summary>
public sealed class HardeningTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("couch-debrief-hardening-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    string PathOf(string name) => Path.Combine(_dir, name);

    /// <summary>Holds the file the way an antivirus scan does: nobody else may open it.</summary>
    static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.None);

    // ---- AtomicFile ----

    [Fact]
    public void An_atomic_write_replaces_the_file_makes_its_folder_and_leaves_no_temp_file()
    {
        var path = Path.Combine(_dir, "new folder", "settings.json");
        AtomicFile.Write(path, "first");
        AtomicFile.Write(path, "second");
        Assert.Equal("second", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void A_failed_atomic_write_keeps_the_old_file_and_leaves_no_temp_file()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = PathOf("settings.json");
        File.WriteAllText(path, "old");
        using (Hold(path))
            Assert.True(Record.Exception(() => AtomicFile.Write(path, "new")) is IOException or UnauthorizedAccessException);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    // ---- Loaders on a held file ----

    [Fact]
    public void Held_settings_load_as_defaults_and_this_run_never_saves_over_them()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = PathOf("settings.json");
        new Settings { AiModel = "kept/model", CoachFirstName = "Agnes" }.Save(path);
        var before = File.ReadAllText(path);

        Settings loaded;
        using (Hold(path)) loaded = Settings.Load(path); // threw IOException and the app never started
        Assert.Equal(new Settings().AiModel, loaded.AiModel);
        Assert.True(loaded.Unread);

        var changed = loaded with { CoachFirstName = "Someone" }; // the app saves copies made with `with`
        Assert.False(changed.Save(path));
        Assert.Equal(before, File.ReadAllText(path));
        Assert.DoesNotContain("Unread", before);
    }

    [Fact]
    public void Saving_settings_into_a_held_file_reports_it_instead_of_throwing()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = PathOf("settings.json");
        new Settings().Save(path);
        using (Hold(path)) Assert.False(new Settings { CoachFirstName = "Agnes" }.Save(path));
        Assert.True(new Settings { CoachFirstName = "Agnes" }.Save(path));
        Assert.Equal("Agnes", Settings.Load(path).CoachFirstName);
    }

    [Fact]
    public void A_held_playtime_file_loads_empty_and_is_not_written_over()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = PathOf("playtime.json");
        PlayLog.Load(path).Begin(new DateTime(2026, 12, 1, 20, 0, 0));
        var before = File.ReadAllText(path);

        PlayLog log;
        using (Hold(path)) log = PlayLog.Load(path);
        Assert.Empty(log.Sessions);
        log.Begin(new DateTime(2026, 12, 21, 20, 0, 0));
        log.Stop(new DateTime(2026, 12, 21, 21, 0, 0));
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void A_held_history_loads_empty_and_is_not_written_over()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = PathOf("history.json");
        var history = GameHistory.Load("steam|1", path);
        history.Skip("broken.replay");
        history.Save();
        var before = File.ReadAllText(path);

        GameHistory held;
        using (Hold(path)) held = GameHistory.Load("steam|1", path);
        Assert.False(held.Knows("broken.replay"));
        held.Skip("other.replay");
        held.Save();
        Assert.Equal(before, File.ReadAllText(path));
    }

    // ---- The AI endpoint ----

    [Theory]
    [InlineData("https://openrouter.ai/api/v1", true)]
    [InlineData("http://localhost:11434/v1", true)]
    [InlineData("http://127.0.0.1:1234/v1", true)]
    [InlineData("http://127.4.5.6/v1", true)]
    [InlineData("http://[::1]:11434/v1", true)]
    [InlineData("http://192.168.1.20:11434/v1", false)]
    [InlineData("http://ai.example.com/v1", false)]
    [InlineData("http://localhost.example.com/v1", false)]
    [InlineData("ftp://localhost/v1", false)]
    public void Plain_http_is_allowed_only_to_this_pc(string url, bool allowed)
    {
        var vm = new SettingsViewModel(new Settings { AiBaseUrl = "https://openrouter.ai/api/v1", AiModel = "m" }) { AiBaseUrl = url };
        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.SaveCommand.Execute(null);
        Assert.Equal(allowed, saved is not null);
        if (!allowed) Assert.Equal("The AI endpoint needs to be a full URL, like https://openrouter.ai/api/v1.", vm.Error);
    }

    // ---- Retry-After ----

    [Fact]
    public void Retry_after_reads_seconds_or_a_date_and_ignores_one_already_past()
    {
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        static HttpResponseMessage With(RetryConditionHeaderValue? v) => new(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = v } };

        Assert.Equal(TimeSpan.FromSeconds(30), CoachClient.RetryAfter(With(new(TimeSpan.FromSeconds(30))), now));
        Assert.Equal(TimeSpan.FromMinutes(2), CoachClient.RetryAfter(With(new(now.AddMinutes(2))), now));
        Assert.Null(CoachClient.RetryAfter(With(new(now.AddMinutes(-2))), now));
        Assert.Null(CoachClient.RetryAfter(With(new(TimeSpan.Zero)), now));
        Assert.Null(CoachClient.RetryAfter(With(null), now));
    }

    // ---- ChatGPT busy on refresh ----

    [Fact]
    public async Task A_busy_refresh_is_try_again_later_and_keeps_the_saved_connection()
    {
        if (!OperatingSystem.IsWindows()) return;
        var token = new ChatGptToken("oaiapp_test", "sub", "at", "rt", DateTimeOffset.UtcNow.AddMinutes(-5), "openid " + ChatGptToken.PlanScope);
        var settings = new Settings { UseChatGpt = true, ChatGptPlanUsage = true, ChatGptTokenProtected = ApiKeyProtector.Protect(token.ToJson()) };
        var saves = 0;

        var e = await Assert.ThrowsAsync<CoachTakeException>(() => ChatGptCoach.FreshTokenAsync(settings,
            (_, _) => throw new ChatGptCoach.ApiException(429, null, TimeSpan.FromSeconds(20)), DateTimeOffset.UtcNow,
            _ => { saves++; return Task.CompletedTask; }, default));

        Assert.Equal(TakeState.RateLimited, e.Kind);
        Assert.Equal(TimeSpan.FromSeconds(20), e.RetryAfter);
        Assert.Equal(0, saves);
    }

    // ---- Crash log ----

    [Fact]
    public void The_crash_log_appends_each_crash_and_never_throws()
    {
        var path = Path.Combine(_dir, "logs", "crash.log");
        CrashLog.Append(new InvalidOperationException("first boom"), path);
        CrashLog.Append(new InvalidOperationException("second boom"), path);
        var text = File.ReadAllText(path);
        Assert.Contains("first boom", text);
        Assert.Contains("second boom", text);
        Assert.Contains("Couch Debrief", text);

        CrashLog.Append(null, path);
        CrashLog.Append(new Exception("nowhere"), Path.Combine(_dir, "bad\0name.log")); // an unwritable path is swallowed
    }
}
