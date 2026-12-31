using CouchDebrief.RocketLeague;

namespace CouchDebrief.App;

/// <summary>"Show me": the game's events go to the one <see cref="MatchTracker"/>, which decides if a command may go out.</summary>
public partial class App
{
    // Tests replace these.
    internal Func<TimeSpan, Task> Wait = Task.Delay;
    /// <summary>When the running game started. A start time that cannot be read counts as long ago: a match may be on.</summary>
    internal Func<DateTime?> GameStart = () => RocketLeagueStartedAt(unreadable: DateTime.MinValue);

    internal IGameWindow? GameWindow = OperatingSystem.IsWindows() ? new GameWindow() : null;

    readonly MatchTracker _matches = new();
    ReplayOpener? _opener;

    internal Task<OpenedReplay> OpenReplay(string path, int frame, string? match) =>
        (_opener ??= new(_statsApi.SendAsync, _matches, wait => Wait(wait), GameWindow)).OpenAsync(path, frame, match);

    internal void OnStatsApiEvent(StatsApiEvent news)
    {
        if (_vm!.Settings.SaveReminder) Remind(r => r.On(news)); // passes it on to the tracker
        else _matches.On(news);
        _opener?.On(news);
        ShowMatch();
    }

    void ShowMatch()
    {
        _vm!.CannotTellMatch = _matches.CannotTell;
        _vm.InMatch = _vm.StatsApi == ViewModels.StatsApiStage.Connected && _matches.MayBeInMatch;
    }
}
