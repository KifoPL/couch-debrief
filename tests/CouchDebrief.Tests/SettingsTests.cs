using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>The coach tone: kept in settings.json, picked in the Settings window.</summary>
public sealed class SettingsTests : IDisposable
{
    readonly string _path = Path.Combine(Path.GetTempPath(), $"couch-debrief-settings-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void The_tone_round_trips_as_a_word()
    {
        new Settings { CoachTone = CoachTone.Savage }.Save(_path);

        Assert.Contains("\"CoachTone\": \"Savage\"", File.ReadAllText(_path));
        Assert.Equal(CoachTone.Savage, Settings.Load(_path).CoachTone);
    }

    [Fact]
    public void A_file_from_before_the_tone_loads_as_honest()
    {
        File.WriteAllText(_path, """{ "CoachFirstName": "Agnes", "AiModel": "some/model" }""");

        var s = Settings.Load(_path);
        Assert.Equal(CoachTone.Honest, s.CoachTone);
        Assert.Equal("Agnes", s.CoachFirstName);
    }

    [Fact]
    public void A_copilot_file_from_before_the_download_loads_unchanged_and_the_players_no_is_kept()
    {
        File.WriteAllText(_path, """{ "UseCopilot": true, "CopilotLogin": "example-player", "CopilotTokenProtected": "t", "CoachFirstName": "Agnes" }""");
        var s = Settings.Load(_path);
        Assert.Equal(new Settings { UseCopilot = true, CopilotLogin = "example-player", CopilotTokenProtected = "t", CoachFirstName = "Agnes" }, s);
        Assert.False(s.CopilotDownloadDeclined);

        (s with { CopilotDownloadDeclined = true }).Save(_path);
        Assert.Equal(s with { CopilotDownloadDeclined = true }, Settings.Load(_path));
    }

    [Fact]
    public void An_empty_file_keeps_every_default()
    {
        File.WriteAllText(_path, "{}");
        Assert.Equal(new Settings(), Settings.Load(_path));
    }

    [Theory]
    [InlineData("\"Brutal\"")] // a tone from a newer build, or a hand edit
    [InlineData("7")]
    [InlineData("\"1\"")]
    [InlineData("null")]
    [InlineData("{ \"x\": 1 }")]
    public void An_unknown_tone_loads_as_honest_and_keeps_every_other_setting(string tone)
    {
        File.WriteAllText(_path, $$"""{ "CoachFirstName": "Agnes", "AiKeyProtected": "secret", "CoachTone": {{tone}}, "AiModel": "some/model" }""");

        var s = Settings.Load(_path);
        Assert.Equal(CoachTone.Honest, s.CoachTone);
        Assert.Equal("Agnes", s.CoachFirstName);
        Assert.Equal("secret", s.AiKeyProtected);
        Assert.Equal("some/model", s.AiModel);
    }

    [Fact]
    public void Settings_start_at_the_saved_tone_and_save_the_picked_one()
    {
        var vm = new SettingsViewModel(new Settings { CoachTone = CoachTone.Gentle });
        Assert.Equal(CoachTone.Gentle, vm.Tone);
        Assert.True(vm.IsGentle);
        Assert.False(vm.IsHonest || vm.IsSavage);

        Settings? saved = null;
        vm.Saved += s => saved = s;
        vm.IsSavage = true;
        Assert.True(vm.IsSavage);
        Assert.False(vm.IsGentle);
        vm.SaveCommand.Execute(null);

        Assert.Equal(CoachTone.Savage, saved?.CoachTone);
    }

    [Fact]
    public void Cancel_keeps_the_saved_tone()
    {
        var original = new Settings { CoachTone = CoachTone.Honest };
        var vm = new SettingsViewModel(original);
        Settings? saved = null;
        vm.Saved += s => saved = s;
        var cancelled = false;
        vm.Cancelled += () => cancelled = true;

        vm.IsGentle = true;
        vm.CancelCommand.Execute(null);

        Assert.True(cancelled);
        Assert.Null(saved);
        Assert.Equal(CoachTone.Honest, original.CoachTone);
    }

    [Fact]
    public void Each_tone_says_what_it_is_like_without_quoting_a_line()
    {
        var attitudes = Enum.GetValues<CoachTone>().Select(SettingsViewModel.Attitude).ToList();
        Assert.Equal(3, attitudes.Distinct().Count());
        Assert.All(attitudes, a => Assert.DoesNotContain('"', a));
    }
}
