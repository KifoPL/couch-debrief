using System.Text.Json;
using System.Text.Json.Nodes;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The six coaches: kept in settings.json, converted from the old tone, picked in Settings, and heard in every prompt.</summary>
public sealed class CoachesTests : IDisposable
{
    readonly string _path = Path.Combine(Path.GetTempPath(), $"couch-debrief-coach-{Guid.NewGuid():N}.json");
    static readonly DateTime At = new(2026, 12, 17, 20, 30, 0);
    static readonly CoachId[] All = Enum.GetValues<CoachId>();

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void Each_coach_has_its_name_pronouns_and_words()
    {
        Assert.Equal(
        [
            ("John", "he/him", "Honest and funny"), ("Marzipan", "they/them", "Soft and kind"), ("Jason", "he/him", "Calm and quiet"),
            ("Vanessa", "she/her", "Sassy and a diva"), ("Yuki", "she/her", "Acts like she doesn't care"), ("Tm8", "he/him", "Your average teammate"),
        ], All.Select(c => (Coaches.Of(c).Name, Coaches.Of(c).Pronouns.Label, Coaches.Of(c).Says)));
        Assert.Equal("Vanessa Debrief", new Settings { Coach = CoachId.Vanessa, CoachFirstName = "" }.CoachName);
        Assert.Equal("Agnes Debrief", new Settings { Coach = CoachId.Yuki, CoachFirstName = " Agnes " }.CoachName);
    }

    // ---- settings.json ----

    [Fact]
    public void A_new_install_has_john_and_no_pronouns()
    {
        var s = Settings.Load(_path);
        Assert.Equal((CoachId.John, PlayerPronouns.NotSet, "John Debrief"), (s.Coach, s.PlayerPronouns, s.CoachName));
    }

    [Fact]
    public void The_coach_and_the_pronouns_round_trip_as_words()
    {
        new Settings { Coach = CoachId.Yuki, PlayerPronouns = PlayerPronouns.They }.Save(_path);

        Assert.Contains("\"Coach\": \"Yuki\"", File.ReadAllText(_path));
        Assert.Contains("\"PlayerPronouns\": \"They\"", File.ReadAllText(_path));
        var s = Settings.Load(_path);
        Assert.Equal((CoachId.Yuki, PlayerPronouns.They), (s.Coach, s.PlayerPronouns));
    }

    /// <summary>A whole file of the last version before the six coaches: only the tone and the variant turn into the coach.</summary>
    [Theory]
    [InlineData("Gentle", "He", "Agnes", CoachId.Marzipan, "Agnes Debrief")]
    [InlineData("Honest", "She", "Agnes", CoachId.John, "Agnes Debrief")]
    [InlineData("gentle", "he", "Agnes", CoachId.Marzipan, "Agnes Debrief")] // read in any case, as before
    [InlineData("SAVAGE", "SHE", "Agnes", CoachId.Tm8, "Agnes Debrief")]
    [InlineData(null, null, null, CoachId.John, "John Debrief")]
    [InlineData("Savage", "They", "Agnes", CoachId.Tm8, "Agnes Debrief")]
    [InlineData("Gentle", "He", "John", CoachId.Marzipan, "Marzipan Debrief")]
    [InlineData("Savage", "She", "Jane", CoachId.Tm8, "Tm8 Debrief")]
    [InlineData("Honest", "They", "Jules", CoachId.John, "John Debrief")]
    [InlineData("Savage", "They", "", CoachId.Tm8, "Tm8 Debrief")]
    [InlineData("Gentle", "She", "Vanessa", CoachId.Marzipan, "Vanessa Debrief")] // typed then, a coach's own name only now
    [InlineData("Savage", "He", "Bartholomew the Third of Gdansk", CoachId.Tm8, "Bartholomew the Third of Gdansk Debrief")]
    public void An_old_file_gets_the_coach_of_its_tone_and_keeps_the_rest(string? tone, string? variant, string? first, CoachId coach, string name)
    {
        var kept = new Settings
        {
            CoachFirstName = first!, ReplayFolderOverride = @"E:\Demos", StartWithWindows = false, StartupAsked = true, TrayHintShown = true,
            PlayerId = "76561198000000002", PlayerName = "nightowl_rl", PlayerPicked = true, DetectedPlayerId = "epic:k",
            AiBaseUrl = "http://localhost:11434/v1", AiModel = "qwen3", AiKeyProtected = "secret",
            UseCopilot = true, CopilotTokenProtected = "copilot", CopilotLogin = "example-player", CopilotDownloadDeclined = true,
            UseChatGpt = true, ChatGptTokenProtected = "chatgpt", ChatGptEmail = "mika@example.com", ChatGptPlanUsage = true,
            SaveReminder = true, ReminderSound = false, ReminderVolume = 37, SaveReminderAsked = true, ShowMe = true, StatsApiPreviousRate = "0",
        };
        Assert.True(kept.Save(_path));
        var old = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.True(old.Remove("Coach") & old.Remove("PlayerPronouns"));
        (old["CoachTone"], old["CoachVariant"]) = (tone, variant);
        File.WriteAllText(_path, old.ToJsonString());

        var s = Settings.Load(_path);
        Assert.Equal((coach, name, PlayerPronouns.NotSet), (s.Coach, s.CoachName, s.PlayerPronouns));
        Assert.Equal(kept with { Coach = coach, CoachFirstName = s.CoachFirstName }, s);

        // Saved with another coach, the file never converts again.
        Assert.True((s with { Coach = CoachId.Vanessa }).Save(_path));
        Assert.DoesNotContain("CoachTone", File.ReadAllText(_path));
        Assert.Equal(s with { Coach = CoachId.Vanessa }, Settings.Load(_path));
    }

    [Fact]
    public void A_file_with_a_coach_ignores_a_tone_that_is_still_in_it()
    {
        File.WriteAllText(_path, """{ "Coach": "Yuki", "CoachTone": "Savage", "CoachFirstName": "Agnes" }""");
        var s = Settings.Load(_path);
        Assert.Equal((CoachId.Yuki, "Agnes"), (s.Coach, s.CoachFirstName));
    }

    [Theory]
    [InlineData("\"Whatever\"")] // a coach of a newer build, or a hand edit
    [InlineData("2")]
    [InlineData("\"1\"")]
    [InlineData("null")]
    [InlineData("[ \"Yuki\" ]")]
    public void An_unknown_value_loads_as_the_default_and_keeps_every_other_setting(string value)
    {
        foreach (var field in new[] { "Coach", "CoachTone", "PlayerPronouns" })
        {
            File.WriteAllText(_path, $$"""{ "CoachFirstName": "Agnes", "AiKeyProtected": "secret", "{{field}}": {{value}}, "AiModel": "some/model" }""");
            Assert.Equal(new Settings { CoachFirstName = "Agnes", AiKeyProtected = "secret", AiModel = "some/model" }, Settings.Load(_path));
        }
    }

    // ---- picked in Settings ----

    static (SettingsViewModel Vm, List<Settings> Saved) Open(Settings? s = null)
    {
        var vm = new SettingsViewModel(s ?? new Settings());
        var saved = new List<Settings>();
        vm.Saved += saved.Add;
        return (vm, saved);
    }

    [Fact]
    public void Picking_a_coach_changes_the_name_the_placeholder_and_the_preview_at_once()
    {
        var (vm, saved) = Open();
        Assert.Equal((CoachId.John, "", "John", "John Debrief"), (vm.Coach, vm.CoachFirstName, vm.NamePlaceholder, vm.CoachPreview));
        Assert.Equal(All.Select(c => Coaches.Of(c).Name), vm.CoachTiles.Select(t => t.Name));
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.CoachTiles[3].IsPicked = true;
        Assert.Equal((CoachId.Vanessa, "", "Vanessa", "Vanessa Debrief"), (vm.Coach, vm.CoachFirstName, vm.NamePlaceholder, vm.CoachPreview));
        Assert.Equal("Vanessa is looking for you in your replays…", vm.LookingLine);
        Assert.Equal(CoachId.Vanessa, Assert.Single(vm.CoachTiles, t => t.IsPicked).Coach);
        Assert.Contains(nameof(vm.CoachPreview), changed);
        Assert.Contains(nameof(vm.NamePlaceholder), changed);
        Assert.Empty(saved); // a pick is a preview until Save

        vm.PlayerPronouns = PlayerPronouns.She;
        vm.SaveCommand.Execute(null);
        Assert.Equal((CoachId.Vanessa, "Vanessa Debrief", PlayerPronouns.She), (saved[0].Coach, saved[0].CoachName, saved[0].PlayerPronouns));
    }

    [Fact]
    public void A_typed_name_stays_on_the_picked_coach_and_a_default_one_follows()
    {
        var (vm, _) = Open();
        vm.CoachFirstName = "Agnes";
        vm.Coach = CoachId.Yuki;
        Assert.Equal(("Agnes", "Agnes Debrief"), (vm.CoachFirstName, vm.CoachPreview));
        Assert.Equal(["John", "Marzipan", "Jason", "Vanessa", "Agnes", "Tm8"], vm.CoachTiles.Select(t => t.Name));

        vm.CoachFirstName = " yuki ";
        vm.Coach = CoachId.Tm8;
        Assert.Equal("Tm8 Debrief", vm.CoachPreview);
    }

    [Fact]
    public void Cancel_keeps_the_saved_coach_name_and_pronouns()
    {
        var (vm, saved) = Open(new Settings { Coach = CoachId.Marzipan, PlayerPronouns = PlayerPronouns.He });
        Assert.Equal((CoachId.Marzipan, true, "Marzipan Debrief"), (vm.Coach, vm.IsHe, vm.CoachPreview));
        var cancelled = false;
        vm.Cancelled += () => cancelled = true;
        vm.Coach = CoachId.Tm8;
        vm.IsThey = true;
        vm.CoachFirstName = "Agnes";
        vm.CancelCommand.Execute(null);
        Assert.True(cancelled);
        Assert.Empty(saved);
    }

    [Fact]
    public void A_null_name_in_the_settings_file_saves_as_the_coachs_own()
    {
        var (vm, saved) = Open(new Settings { Coach = CoachId.Jason, CoachFirstName = null! });
        vm.SaveCommand.Execute(null);
        Assert.Equal("Jason Debrief", saved[0].CoachName);
    }

    [Theory]
    [InlineData(CoachId.John, "John is watching. Save a replay and he'll have notes.", "his take")]
    [InlineData(CoachId.Marzipan, "Marzipan is watching. Save a replay and they'll have notes.", "their take")]
    [InlineData(CoachId.Vanessa, "Vanessa is watching. Save a replay and she'll have notes.", "her take")]
    public void The_window_refers_to_the_coach_by_their_pronouns_not_the_players(CoachId coach, string status, string take)
    {
        var vm = new MainViewModel(new Settings { Coach = coach, CoachFirstName = "", PlayerPronouns = PlayerPronouns.They }) { GameRunning = true };
        Assert.Equal(status, vm.Status);
        Assert.Contains(take, vm.NoKeyLine);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.Settings = vm.Settings with { Coach = CoachId.Yuki, CoachFirstName = "Agnes" };
        Assert.Equal("Agnes is watching. Save a replay and she'll have notes.", vm.Status);
        Assert.Contains(nameof(vm.Status), changed);
        Assert.Contains(nameof(vm.NoKeyLine), changed);
    }

    // ---- the prompts ----

    /// <summary>Take with a fix, take without, session, goal and question, as (what, system prompt).</summary>
    static (string What, string System)[] Prompts(CoachId coach, PlayerPronouns player)
    {
        var first = Coaches.Of(coach).Name;
        var bad = DashboardFixture.Game(At, win: false, dc: 9);
        IReadOnlyList<GoalGame> Games(int n, double of) => [.. Enumerable.Range(0, n).Select(i => new GoalGame($"{of}-{i}", At.AddHours(i), "L", of, 1))];
        var goal = new Goal("double_commits", 2, At, Games(30, 5)) { Games = Games(15, 9), Result = GoalResult.Worse };
        var facts = new MainViewModel(new Settings()) { Clock = () => At, History = DashboardFixture.HistoryWithPast(At) }.Facts();
        return
        [
            ("take", CoachPrompt.Build(bad, first, coach, player: player).System),
            ("take without advice", CoachPrompt.Build(DashboardFixture.Game(At, win: true, dc: 1), first, coach, player: player).System),
            ("session", CoachPrompt.BuildSession(Baseline.Session([bad], [], TimeSpan.FromMinutes(6)), first, coach, player: player).System),
            ("goal", CoachPrompt.BuildGoal(goal, first, coach, player).System),
            ("ask", CoachPrompt.BuildAsk(facts, [], "What went wrong?", first, coach, player).System),
        ];
    }

    [Fact]
    public void Every_prompt_has_the_coachs_own_voice_and_no_word_of_the_old_setting()
    {
        var voices = new Dictionary<string, HashSet<string>>();
        foreach (var coach in All)
            foreach (var (what, system) in Prompts(coach, PlayerPronouns.NotSet))
            {
                Assert.StartsWith($"You are {Coaches.Of(coach).Name} Debrief ({Coaches.Of(coach).Pronouns.Label}), a gamepad thumbstick on a couch", system);
                Assert.Contains("No swearing, no slurs, nothing about the player's looks, family or life", system);
                var manner = Enum.GetValues<CoachPrompt.Moment>().Select(m => CoachPrompt.Manner(coach, m)).Single(m => system.Contains(m, StringComparison.Ordinal));
                Assert.True(voices.TryAdd(what, [manner]) || voices[what].Add(manner), $"{coach} sounds like another coach in the {what}");
                Assert.DoesNotMatch("(?i)\\b(gentle|savage|tone:)\\b|tone: honest", system);
                Assert.DoesNotContain('"', system); // how they talk, never a line to say
                Assert.DoesNotContain('“', system);
            }
        Assert.All(voices.Values, v => Assert.Equal(6, v.Count));
    }

    [Fact]
    public void The_voices_say_what_was_decided()
    {
        string Of(CoachId c) => CoachPrompt.Manner(c, CoachPrompt.Moment.Fix);
        Assert.All(["Candy-sweet", "mean every word", "never sarcastic", "never a roast", "never laughing at them", "No pet names, no diminutives", "never a list of mistakes"], w => Assert.Contains(w, Of(CoachId.Marzipan)));
        Assert.All(["few words", "nonchalant", "never flirty", "yeah, bro, okay, alright and sure"], w => Assert.Contains(w, Of(CoachId.Jason)));
        Assert.All(["most popular girl in school", "a young woman", "Slay and yas queen", "not in every line"], w => Assert.Contains(w, Of(CoachId.Vanessa)));
        Assert.All(["act like you don't care", "small teasing", "the care slips out", "end in a full stop"], w => Assert.Contains(w, Of(CoachId.Yuki)));
        Assert.All(["solo queue", "no mercy", "never the person", "roasts with a grin", "never creepy"], w => Assert.Contains(w, Of(CoachId.Tm8)));
        Assert.All(Enum.GetValues<CoachPrompt.Moment>(), m => Assert.Contains("never creepy", CoachPrompt.Manner(CoachId.Tm8, m)));
        Assert.DoesNotContain("drag", Of(CoachId.Vanessa), StringComparison.OrdinalIgnoreCase); // a woman, as decided on 2027-01-01
    }

    [Fact]
    public void Every_prompt_says_which_words_fit_the_player()
    {
        foreach (var coach in All)
        {
            Assert.All(Prompts(coach, PlayerPronouns.He), p => Assert.Contains("The player goes by he/him", p.System));
            Assert.All(Prompts(coach, PlayerPronouns.She), p => Assert.Contains("The player goes by she/her", p.System));
            Assert.All(Prompts(coach, PlayerPronouns.They), p => Assert.Contains("The player goes by they/them", p.System));
            Assert.All(Prompts(coach, PlayerPronouns.NotSet), p =>
            {
                Assert.Contains("You don't know the player's pronouns: use no word that makes them a man or a woman", p.System);
                Assert.Equal(coach == CoachId.Vanessa, p.System.Contains("Only yas queen is for everybody", StringComparison.Ordinal));
            });
        }
    }

    /// <summary>The same rule as his reminder line: a player who goes by she/her or they/them is no bro.</summary>
    [Theory]
    [InlineData(PlayerPronouns.NotSet, true)]
    [InlineData(PlayerPronouns.He, true)]
    [InlineData(PlayerPronouns.She, false)]
    [InlineData(PlayerPronouns.They, false)]
    public void Jason_says_bro_only_where_it_fits(PlayerPronouns player, bool bro) => Assert.All(Prompts(CoachId.Jason, player), p =>
    {
        Assert.Equal(bro, System.Text.RegularExpressions.Regex.IsMatch(p.System, @"\bbro\b"));
        Assert.Contains(bro ? "yeah, bro, okay, alright and sure" : "yeah, okay, alright and sure", p.System);
    });

    [Theory]
    [InlineData(PlayerPronouns.NotSet, "Slay and yas queen are words")]
    [InlineData(PlayerPronouns.He, "Slay and yas king are words")]
    [InlineData(PlayerPronouns.She, "Slay and yas queen are words")]
    [InlineData(PlayerPronouns.They, "Slay is a word")]
    public void Vanessas_yas_agrees_with_the_player(PlayerPronouns player, string words) => Assert.All(Prompts(CoachId.Vanessa, player), p =>
    {
        Assert.Contains(words + " you use now and then, not in every line.", p.System);
        Assert.Equal(player != PlayerPronouns.They, p.System.Contains("yas ", StringComparison.Ordinal));
        if (player == PlayerPronouns.He) Assert.DoesNotContain("yas queen", p.System);
    });

    [Theory]
    [InlineData(CoachId.Vanessa)]
    [InlineData(CoachId.Marzipan)]
    public async Task The_client_sends_the_saved_coach_and_pronouns_in_the_take_and_the_summary(CoachId coach)
    {
        var settings = new Settings
        {
            AiBaseUrl = "https://ai.test/v1", AiModel = "m", Coach = coach, CoachFirstName = "", PlayerPronouns = PlayerPronouns.She, UseCopilot = true, CopilotTokenProtected = "t",
        };
        var game = DashboardFixture.Game(At, win: false);
        var asked = new List<(string System, string User)>();
        CoachClient.PlanAsk copilot = (system, user, _, _) => { asked.Add((system, user)); return Task.FromResult("Sit back."); };
        using var http = new HttpClient();

        await CoachClient.AskAsync(http, settings, null, game, default, copilot: copilot);
        var session = Baseline.Session([game], [], TimeSpan.FromMinutes(6));
        await CoachClient.AskSessionAsync(http, settings, null, session, default, copilot);

        var name = Coaches.Of(coach).Name;
        Assert.Equal([CoachPrompt.Build(game, name, coach, player: PlayerPronouns.She), CoachPrompt.BuildSession(session, name, coach, player: PlayerPronouns.She)], asked);
        _ = JsonDocument.Parse(asked[0].User); // the numbers stay plain JSON
    }
}
