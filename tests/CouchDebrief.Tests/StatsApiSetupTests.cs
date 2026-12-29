using System.Text;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;
using Result = CouchDebrief.RocketLeague.StatsApiSetupResult;

namespace CouchDebrief.Tests;

/// <summary>Turning the Stats API on and off in the game's ini file, on temporary files.</summary>
[Collection(HeadlessUi.Name)] // the app wiring needs the UI thread
public sealed class StatsApiSetupTests : IDisposable
{
    const string Section = "[TAGame.MatchStatsExporter_TA]";
    static readonly Settings Off = new() { Unread = true }; // unread settings are never saved, so the real file stays out of this
    // Two features that need the API, played by two settings that exist.
    static readonly Settings One = Off with { UseCopilot = true }, Both = One with { UseChatGpt = true };

    readonly string _root = Directory.CreateTempSubdirectory("cd-stats").FullName;
    readonly string _file;
    readonly StatsApiSetup _setup;

    public StatsApiSetupTests()
    {
        _file = Path.Combine(_root, "Config", "TAStatsAPI.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        _setup = new(_file) { Needed = s => s.UseCopilot || s.UseChatGpt };
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    readonly List<Settings> _saves = [];
    bool Save(Settings settings) { _saves.Add(settings); return true; }

    /// <summary>From the settings saved last (or <paramref name="now"/>) to the wanted ones; what it returns is what is saved.</summary>
    Settings Apply(Settings wanted, Settings? now = null)
    {
        now ??= _saves.LastOrDefault(Off);
        var (result, applied) = _setup.Apply(now, wanted, Save);
        Assert.Equal(Result.Ok, result);
        Assert.Equal(applied, _saves.LastOrDefault(now));
        return applied;
    }

    string Text => File.ReadAllText(_file);

    [Fact]
    public void Only_the_save_reminder_and_show_me_need_the_api()
    {
        Assert.True(StatsApiSetup.NeededBy(Off with { SaveReminder = true }));
        Assert.True(StatsApiSetup.NeededBy(Off with { ShowMe = true }));
        Assert.False(StatsApiSetup.NeededBy(Both));
        Assert.Equal((Result.Ok, Both), new StatsApiSetup(_file).Apply(Off, Both, Save));
        Assert.Equal([Both], _saves);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(_file)!));
    }

    [Theory]
    [InlineData("\r\n", "utf-8")]
    [InlineData("\n", "utf-8")]
    [InlineData("\r\n", "utf-8-bom")]
    [InlineData("\r\n", "utf-16")]
    [InlineData("\n", "utf-16BE")]
    [InlineData("\r\n", "latin1")]
    public void Changes_the_rate_and_no_other_byte_and_puts_it_back(string eol, string encoding)
    {
        var enc = encoding == "utf-8-bom" ? new UTF8Encoding(true) : encoding == "utf-8" ? new UTF8Encoding(false) : Encoding.GetEncoding(encoding);
        byte[] File_(string rate) => [.. enc.GetPreamble(), .. enc.GetBytes(string.Join(eol,
            Section, "; PacketSendRate=5 café", $" packetsendrate = {rate}  ; per second", "Port=50000", "", "[Other]", "PacketSendRate=0", "Odd line"))];
        File.WriteAllBytes(_file, File_("0.000000"));

        var on = Apply(One);
        Assert.Equal(File_("1"), File.ReadAllBytes(_file));
        Assert.Equal("0.000000", on.StatsApiPreviousRate);
        Assert.Equal(50000, _setup.Port);

        Assert.Null(Apply(on with { UseCopilot = false }).StatsApiPreviousRate);
        Assert.Equal(File_("0.000000"), File.ReadAllBytes(_file));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(_file)!)); // no temporary file left
    }

    [Theory]
    [InlineData(null, Section + "\r\nPacketSendRate=1\r\nPort=49123\r\n")]
    [InlineData("", Section + "\r\nPacketSendRate=1\r\nPort=49123\r\n")]
    [InlineData("[Other]\nPacketSendRate=9", "[Other]\nPacketSendRate=9\n" + Section + "\nPacketSendRate=1\nPort=49123\n")]
    [InlineData(Section, Section + "\r\nPacketSendRate=1\r\nPort=49123")]
    [InlineData(Section + "\r\nPort=1\r\n[Other]\r\nPacketSendRate=9\r\n", Section + "\r\nPacketSendRate=1\r\nPort=1\r\n[Other]\r\nPacketSendRate=9\r\n")]
    [InlineData(Section + "\nPacketSendRate=\nPort=1", Section + "\nPacketSendRate=1\nPort=1")]
    [InlineData(Section + "\nPacketSendRate=0\nWebPort=5", Section + "\nPort=49123\nPacketSendRate=1\nWebPort=5")]
    [InlineData(Section + "\nPacketSendRate=0\nPort=", Section + "\nPacketSendRate=1\nPort=")] // a Port that is there is the player's
    public void Adds_what_is_missing(string? before, string after)
    {
        if (before is not null) File.WriteAllText(_file, before);
        Assert.Equal("0", Apply(One).StatsApiPreviousRate);
        Assert.Equal(after, Text);
    }

    [Fact]
    public void No_config_folder_is_reported_and_not_made()
    {
        Directory.Delete(Path.GetDirectoryName(_file)!);
        Assert.Equal((Result.NoFolder, Off), _setup.Apply(Off, One, Save));
        Assert.Empty(_saves);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
        Assert.Equal(StatsApiSetup.DefaultPort, _setup.Port);
        Assert.False(_setup.NeedsRestart(DateTime.Now));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void A_file_it_cannot_write_stays_whole(bool readOnly, bool turnOn)
    {
        var text = $"{Section}\r\nPacketSendRate={(turnOn ? 0 : 1)}\r\n";
        File.WriteAllText(_file, text);
        var (now, wanted) = turnOn ? (Off, One) : (One with { StatsApiPreviousRate = "0" }, Off with { StatsApiPreviousRate = "0" });
        using (var held = readOnly ? null : new FileStream(_file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            if (readOnly) File.SetAttributes(_file, FileAttributes.ReadOnly);
            // Turning off counts all the same, and keeps the old rate for the next try.
            Assert.Equal((Result.Locked, turnOn ? now : wanted), _setup.Apply(now, wanted, Save));
            if (readOnly) File.SetAttributes(_file, FileAttributes.Normal);
        }
        Assert.Equal(turnOn ? now : wanted, _saves.LastOrDefault(now)); // a note of the old rate is taken back
        Assert.Equal(text, Text);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(_file)!));
    }

    [Fact]
    public void An_app_that_stops_before_the_last_save_still_knows_the_rate_was_its_own()
    {
        File.WriteAllText(_file, Section + "\nPacketSendRate=0\nPort=1\n");
        var onDisk = Off;
        var atSave = new List<string>();
        Assert.Throws<OperationCanceledException>(() => _setup.Apply(Off, One, s =>
        {
            atSave.Add(Text);
            if (atSave.Count == 2) throw new OperationCanceledException(); // the app stops here
            onDisk = s;
            return true;
        }));
        Assert.Contains("PacketSendRate=0", atSave[0]); // the old rate is saved before the file changes
        Assert.Contains("PacketSendRate=1", Text);
        Assert.Equal(Off with { StatsApiPreviousRate = "0" }, onDisk);

        Assert.Null(Apply(onDisk, onDisk).StatsApiPreviousRate); // the next start: no feature is on, so the old rate comes back
        Assert.Contains("PacketSendRate=0", Text);
    }

    [Fact]
    public void Settings_that_cannot_be_saved_leave_the_file_alone()
    {
        Assert.Equal((Result.NotSaved, Off), _setup.Apply(Off, One, _ => false));
        Assert.False(File.Exists(_file));
    }

    [Theory]
    [InlineData("the player's own rate", 30, 0)]
    [InlineData("turn on, last save fails", 0, 1)]
    [InlineData("turn on without a file, last save fails", null, 1)]
    [InlineData("turn off", 1, 0)]
    [InlineData("nothing needs the API", 0, 0)]
    public void A_save_that_fails_is_reported_and_changes_nothing(string why, int? rate, int savesThatWork)
    {
        var text = rate is null ? null : $"{Section}\nPacketSendRate={rate}\n";
        if (text is not null) File.WriteAllText(_file, text);
        var on = One with { StatsApiPreviousRate = "0" };
        var (now, wanted) = why switch
        {
            "turn off" => (on, on with { UseCopilot = false }),
            "nothing needs the API" => (Off, Off with { PlayerName = "Agnes" }),
            _ => (Off, One),
        };
        Assert.Equal((Result.NotSaved, now), _setup.Apply(now, wanted, s => savesThatWork-- > 0));
        Assert.Equal(text, File.Exists(_file) ? Text : null);
    }

    [Fact]
    public void An_older_copy_of_the_settings_does_not_lose_the_old_rate()
    {
        File.WriteAllText(_file, Section + "\nPacketSendRate=0\nPort=1\n");
        var now = One with { StatsApiPreviousRate = "5" };
        Assert.Equal("5", Apply(Both, now).StatsApiPreviousRate); // the game lost the change, so it is written again
        Assert.Contains("PacketSendRate=1", Text);

        Assert.Null(Apply(Off, now).StatsApiPreviousRate);
        Assert.Contains("PacketSendRate=5", Text);
    }

    [Theory]
    [InlineData("utf-16", false)]
    [InlineData("utf-16BE", false)]
    [InlineData("utf-16", true)]
    public void A_file_in_an_encoding_it_cannot_keep_is_left_whole(string encoding, bool cutInHalf)
    {
        var enc = Encoding.GetEncoding(encoding);
        byte[] bytes = [.. cutInHalf ? enc.GetPreamble() : [], .. enc.GetBytes(Section + "\r\nPacketSendRate=0\r\n"), .. cutInHalf ? "x"u8 : []];
        File.WriteAllBytes(_file, bytes);
        Assert.Equal((Result.Locked, Off), _setup.Apply(Off, One, Save));
        Assert.Empty(_saves);
        Assert.Equal(bytes, File.ReadAllBytes(_file));
    }

    [Fact]
    public void A_rate_the_player_set_is_never_touched()
    {
        const string text = Section + "\nPacketSendRate=30\n";
        File.WriteAllText(_file, text);
        var on = Apply(One);
        Assert.Null(on.StatsApiPreviousRate);
        Apply(on with { UseCopilot = false });
        Assert.Equal(text, Text);

        // The same when the player changed it after the app turned the API on.
        Assert.Null(Apply(Off with { StatsApiPreviousRate = "0" }).StatsApiPreviousRate);
        Assert.Equal(text, Text);
    }

    [Fact]
    public void Only_the_last_feature_turned_off_puts_the_old_rate_back()
    {
        File.WriteAllText(_file, Section + "\nPacketSendRate=0\n");
        var both = Apply(Both);
        var written = File.GetLastWriteTimeUtc(_file);
        var one = Apply(both with { UseCopilot = false });
        Assert.Equal(written, File.GetLastWriteTimeUtc(_file));
        Assert.Contains("PacketSendRate=1", Text);

        Apply(one with { UseChatGpt = false });
        Assert.Contains("PacketSendRate=0", Text);
    }

    [Fact]
    public void Needs_a_restart_when_written_after_the_game_started()
    {
        var on = Apply(One);
        Assert.True(_setup.NeedsRestart(DateTime.Now.AddMinutes(-1)));
        Assert.False(_setup.NeedsRestart(DateTime.Now.AddMinutes(1)));
        Apply(on with { UseCopilot = false });
        Assert.False(_setup.NeedsRestart(DateTime.Now.AddMinutes(-1))); // off: nothing to restart for
    }

    [Theory]
    [InlineData("50000", 50000)]
    [InlineData("0", 49123)]
    [InlineData("70000", 49123)]
    [InlineData("-5", 49123)]
    [InlineData("abc", 49123)]
    public void The_port_is_the_one_in_the_file_or_the_default(string port, int expected)
    {
        File.WriteAllText(_file, $"[Other]\nPort=1\n{Section}\nWebPort=2\nPort={port}\n");
        Assert.Equal(expected, _setup.Port);
    }

    [Fact]
    public void The_file_is_beside_the_players_own_demos_folder_or_in_the_default_place()
    {
        var game = Path.Combine(_root, "TAGame");
        var demos = Path.Combine(game, "Demos");
        var usual = CouchDebrief.RocketLeague.RocketLeague.StatsApiFile();
        Assert.EndsWith(Path.Combine("TAGame", "Config", "TAStatsAPI.ini"), usual);
        Assert.Equal(usual, CouchDebrief.RocketLeague.RocketLeague.StatsApiFile(demos)); // no Config folder beside it

        var config = Directory.CreateDirectory(Path.Combine(game, "Config")).FullName;
        Assert.Equal(Path.Combine(config, "TAStatsAPI.ini"), CouchDebrief.RocketLeague.RocketLeague.StatsApiFile(demos + Path.DirectorySeparatorChar));
        Assert.Equal(usual, CouchDebrief.RocketLeague.RocketLeague.StatsApiFile(_root));
        Assert.Equal(usual, CouchDebrief.RocketLeague.RocketLeague.StatsApiFile("")); // an emptied field in Settings
    }

    [Fact]
    public void The_old_rate_is_kept_in_the_settings_file()
    {
        var path = Path.Combine(_root, "settings.json");
        new Settings { StatsApiPreviousRate = "0.5" }.Save(path);
        Assert.Equal("0.5", Settings.Load(path).StatsApiPreviousRate);
        Assert.Null(new Settings().StatsApiPreviousRate);
    }

    [Fact]
    public Task The_app_leaves_the_file_and_the_socket_alone_while_nothing_needs_the_api() => Ui(app =>
    {
        app.StatsApiSetup = _ => new(_file); // the app's own answer to "does any feature need it?"
        app._vm!.GameRunning = true;
        app.SyncStatsApi();
        Assert.Equal(StatsApiStatus.Stopped, app._statsApi.Status);
        app._vm.GameRunning = false;
        app.RepairStatsApi();
        app.SyncStatsApi();
        Assert.False(File.Exists(_file));
    });

    [Fact]
    public Task The_app_connects_only_while_the_game_runs_and_writes_a_lost_change_again_when_it_closes() => Ui(app =>
    {
        app.StatsApiSetup = _ => _setup;
        app._vm!.Settings = One with { StatsApiPreviousRate = "0" };
        File.WriteAllText(_file, Section + "\nPacketSendRate=0\nPort=1\n"); // the game wrote its own file again
        app.SyncStatsApi();
        Assert.Equal(StatsApiStatus.Stopped, app._statsApi.Status);

        app._vm.GameRunning = true;
        app.SyncStatsApi();
        Assert.NotEqual(StatsApiStatus.Stopped, app._statsApi.Status);
        Assert.Contains("PacketSendRate=0", Text);

        app._vm.GameRunning = false;
        app.RepairStatsApi();
        app.SyncStatsApi();
        Assert.Equal(StatsApiStatus.Stopped, app._statsApi.Status);
        Assert.Contains("PacketSendRate=1", Text);
        Assert.Equal("0", app._vm.Settings.StatsApiPreviousRate);
    });

    static Task Ui(Action<CouchDebrief.App.App> test) => ScreenshotTests.Session.Dispatch(() =>
        test(new() { _vm = new MainViewModel(Off) }), CancellationToken.None);
}
