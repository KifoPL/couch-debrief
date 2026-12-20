using System.Text.Json;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The three coaches (John he/him, Jane she/her, Jules they/them): kept in settings.json, picked in Settings, named in the prompt.</summary>
public sealed class CoachVariantTests : IDisposable
{
    readonly string _path = Path.Combine(Path.GetTempPath(), $"couch-debrief-variant-{Guid.NewGuid():N}.json");
    static readonly DateTime At = new(2026, 12, 17, 20, 30, 0);

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void Each_coach_has_its_name_and_pronouns()
    {
        Assert.Equal(["John", "Jane", "Jules"], Enum.GetValues<CoachVariant>().Select(Coaches.DefaultFirst));
        Assert.Equal(["he/him", "she/her", "they/them"], Enum.GetValues<CoachVariant>().Select(v => Coaches.PronounsOf(v).Label));
        Assert.Equal(["he'll", "she'll", "they'll"], Enum.GetValues<CoachVariant>().Select(v => Coaches.PronounsOf(v).Will));
        Assert.Equal("Jane Debrief", new Settings { CoachVariant = CoachVariant.She, CoachFirstName = "" }.CoachName);
        Assert.Equal("Agnes Debrief", new Settings { CoachVariant = CoachVariant.They, CoachFirstName = " Agnes " }.CoachName);
    }

    [Fact]
    public void The_coach_round_trips_as_a_word()
    {
        new Settings { CoachVariant = CoachVariant.They }.Save(_path);

        Assert.Contains("\"CoachVariant\": \"They\"", File.ReadAllText(_path));
        Assert.Equal(CoachVariant.They, Settings.Load(_path).CoachVariant);
    }

    [Theory]
    [InlineData("She", "Jane Debrief", "(she/her)")]
    [InlineData("They", "Jules Debrief", "(they/them)")]
    public void A_file_with_a_coach_and_no_name_goes_by_that_coachs_name(string variant, string name, string label)
    {
        File.WriteAllText(_path, $$"""{ "CoachVariant": "{{variant}}" }""");

        var s = Settings.Load(_path);
        Assert.Equal(name, s.CoachName);
        Assert.StartsWith($"You are {name} {label},", CoachPrompt.Build(DashboardFixture.Game(At, win: false), s.CoachFirst, variant: s.CoachVariant).System);
        Assert.Equal(name, new SettingsViewModel(s).CoachPreview);
    }

    [Fact]
    public void A_file_with_a_typed_name_keeps_it_for_any_coach()
    {
        File.WriteAllText(_path, """{ "CoachFirstName": "Agnes", "CoachVariant": "They" }""");
        Assert.Equal("Agnes Debrief", Settings.Load(_path).CoachName);
    }

    [Fact]
    public void A_file_from_before_the_coaches_loads_as_john()
    {
        File.WriteAllText(_path, """{ "CoachFirstName": "Agnes", "CoachTone": "Savage" }""");

        var s = Settings.Load(_path);
        Assert.Equal(CoachVariant.He, s.CoachVariant);
        Assert.Equal(CoachTone.Savage, s.CoachTone);
        File.WriteAllText(_path, "{}"); // no name and no coach: John
        Assert.Equal("John Debrief", Settings.Load(_path).CoachName);
    }

    [Theory]
    [InlineData("\"Whatever\"")]
    [InlineData("2")]
    [InlineData("\"1\"")]
    [InlineData("null")]
    [InlineData("[ \"She\" ]")]
    public void An_unknown_coach_loads_as_john_and_keeps_every_other_setting(string variant)
    {
        File.WriteAllText(_path, $$"""{ "CoachFirstName": "Agnes", "AiKeyProtected": "secret", "CoachVariant": {{variant}}, "CoachTone": "Gentle", "AiModel": "some/model" }""");

        var s = Settings.Load(_path);
        Assert.Equal(CoachVariant.He, s.CoachVariant);
        Assert.Equal("Agnes", s.CoachFirstName);
        Assert.Equal("secret", s.AiKeyProtected);
        Assert.Equal(CoachTone.Gentle, s.CoachTone);
        Assert.Equal("some/model", s.AiModel);
    }

    [Fact]
    public void Default_settings_open_on_john_and_save_him()
    {
        var vm = new SettingsViewModel(new Settings());
        Assert.Equal(CoachVariant.He, vm.Variant);
        Assert.True(vm.IsHe);
        Assert.False(vm.IsShe || vm.IsThey);
        Assert.Equal("", vm.CoachFirstName); // the field shows John as its placeholder
        Assert.Equal("John", vm.NamePlaceholder);
        Assert.Equal("John Debrief", vm.CoachPreview);
        Assert.Equal(("John", "Jane", "Jules"), (vm.HeName, vm.SheName, vm.TheyName));

        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.SaveCommand.Execute(null);
        Assert.Equal(CoachVariant.He, saved!.CoachVariant);
        Assert.Equal("John Debrief", saved.CoachName);
    }

    [Fact]
    public void An_untyped_name_follows_the_picked_coach()
    {
        var vm = new SettingsViewModel(new Settings());
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.IsShe = true;
        Assert.True(vm.IsShe);
        Assert.False(vm.IsHe);
        Assert.Equal("", vm.CoachFirstName); // the field shows Jane as its placeholder
        Assert.Equal("Jane", vm.NamePlaceholder);
        Assert.Equal("Jane Debrief", vm.CoachPreview);
        Assert.Equal("Jane is looking for you in your replays…", vm.LookingLine);
        Assert.Contains(nameof(vm.CoachPreview), changed);
        Assert.Contains(nameof(vm.SheName), changed);

        vm.IsThey = true;
        Assert.Equal("Jules Debrief", vm.CoachPreview);

        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.SaveCommand.Execute(null);
        Assert.Equal(CoachVariant.They, saved!.CoachVariant);
        Assert.Equal("Jules Debrief", saved.CoachName);
    }

    [Fact]
    public void A_default_name_typed_by_hand_still_follows()
    {
        var vm = new SettingsViewModel(new Settings()) { CoachFirstName = " jane " };
        vm.IsThey = true;
        Assert.Equal("Jules Debrief", vm.CoachPreview);
    }

    [Fact]
    public void A_typed_name_stays_when_switching_coach_and_shows_on_the_picked_tile()
    {
        var vm = new SettingsViewModel(new Settings()) { IsShe = true, CoachFirstName = "Agnes" };
        Assert.Equal(("John", "Agnes", "Jules"), (vm.HeName, vm.SheName, vm.TheyName));

        vm.IsThey = true;
        Assert.Equal("Agnes", vm.CoachFirstName);
        Assert.Equal("Agnes Debrief", vm.CoachPreview);
        Assert.Equal(("John", "Jane", "Agnes"), (vm.HeName, vm.SheName, vm.TheyName));

        vm.IsHe = true;
        Assert.Equal("Agnes Debrief", vm.CoachPreview);
    }

    [Fact]
    public void A_null_name_in_the_settings_file_saves_as_the_coach_default()
    {
        var vm = new SettingsViewModel(new Settings { CoachVariant = CoachVariant.They, CoachFirstName = null! });
        Assert.Equal("", vm.CoachFirstName);

        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.SaveCommand.Execute(null);
        Assert.Equal("Jules Debrief", saved!.CoachName);
    }

    [Fact]
    public void Settings_open_on_the_saved_coach_and_cancel_keeps_it()
    {
        var vm = new SettingsViewModel(new Settings { CoachVariant = CoachVariant.She, CoachFirstName = "" });
        Assert.True(vm.IsShe);
        Assert.Equal("", vm.CoachFirstName);
        Assert.Equal("Jane Debrief", vm.CoachPreview);

        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.IsHe = true;
        vm.CancelCommand.Execute(null);
        Assert.Null(saved);
    }

    [Theory]
    [InlineData(CoachVariant.He, "John is watching. Save a replay and he'll have notes.", "his take")]
    [InlineData(CoachVariant.She, "Jane is watching. Save a replay and she'll have notes.", "her take")]
    [InlineData(CoachVariant.They, "Jules is watching. Save a replay and they'll have notes.", "their take")]
    public void The_dashboard_refers_to_the_saved_coach_by_their_pronouns(CoachVariant variant, string status, string take)
    {
        var vm = new MainViewModel(new Settings { CoachVariant = variant, CoachFirstName = "" }) { GameRunning = true };
        Assert.Equal(status, vm.Status);
        Assert.Contains(take, vm.NoKeyLine);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.Settings = vm.Settings with { CoachVariant = CoachVariant.She, CoachFirstName = "Agnes" };
        Assert.Equal("Agnes is watching. Save a replay and she'll have notes.", vm.Status);
        Assert.Contains(nameof(vm.Status), changed);
        Assert.Contains(nameof(vm.NoKeyLine), changed);
    }

    [Theory]
    [InlineData(CoachVariant.He, "(he/him)")]
    [InlineData(CoachVariant.She, "(she/her)")]
    [InlineData(CoachVariant.They, "(they/them)")]
    public void The_persona_names_the_coach_and_their_pronouns_and_nothing_else_changes(CoachVariant variant, string label)
    {
        var game = DashboardFixture.Game(At, win: false);
        var he = CoachPrompt.Build(game, "Agnes", CoachTone.Savage);
        var take = CoachPrompt.Build(game, "Agnes", CoachTone.Savage, variant: variant);
        Assert.StartsWith($"You are Agnes Debrief {label}, a gamepad thumbstick on a couch", take.System);
        Assert.Equal(he.System.Replace("(he/him)", label, StringComparison.Ordinal), take.System);
        Assert.Equal(he.User, take.User); // the coach never changes the numbers

        var session = Baseline.Session([game], [], TimeSpan.FromMinutes(6));
        var sum = CoachPrompt.BuildSession(session, "Agnes", CoachTone.Gentle, variant);
        Assert.StartsWith($"You are Agnes Debrief {label}, ", sum.System);
        Assert.Equal(CoachPrompt.BuildSession(session, "Agnes", CoachTone.Gentle).User, sum.User);
    }

    /// <summary>The coach speaks fresh every time: the persona describes character and gives no line or quote to repeat.</summary>
    [Fact]
    public void The_persona_gives_no_lines_to_say()
    {
        foreach (var v in Enum.GetValues<CoachVariant>())
            foreach (var tone in Enum.GetValues<CoachTone>())
            {
                var system = CoachPrompt.Build(DashboardFixture.Game(At, win: true), Coaches.DefaultFirst(v), tone, variant: v).System;
                Assert.DoesNotContain('"', system);
                Assert.DoesNotContain('“', system);
            }
    }

    [Theory]
    [InlineData(CoachVariant.She)]
    [InlineData(CoachVariant.They)]
    public async Task The_client_sends_the_saved_coach_in_the_take_and_the_summary(CoachVariant variant)
    {
        var settings = new Settings { AiBaseUrl = "https://ai.test/v1", AiModel = "m", CoachVariant = variant, CoachFirstName = "" };
        var game = DashboardFixture.Game(At, win: false);
        var asked = new List<(string System, string User)>();
        CoachClient.CopilotAsk copilot = (system, user, _) => { asked.Add((system, user)); return Task.FromResult("Sit back."); };
        using var http = new HttpClient();

        await CoachClient.AskAsync(http, settings with { UseCopilot = true, CopilotTokenProtected = "t" }, null, game, default, copilot: copilot);
        var session = Baseline.Session([game], [], TimeSpan.FromMinutes(6));
        await CoachClient.AskSessionAsync(http, settings with { UseCopilot = true, CopilotTokenProtected = "t" }, null, session, default, copilot);

        Assert.Equal([CoachPrompt.Build(game, Coaches.DefaultFirst(variant), CoachTone.Honest, variant: variant),
            CoachPrompt.BuildSession(session, Coaches.DefaultFirst(variant), CoachTone.Honest, variant)], asked);
        Assert.All(asked, a => Assert.Contains($"({Coaches.PronounsOf(variant).Label})", a.System));
        _ = JsonDocument.Parse(asked[0].User); // the numbers stay plain JSON
    }
}
