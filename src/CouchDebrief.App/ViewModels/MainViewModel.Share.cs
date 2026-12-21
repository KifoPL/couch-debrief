using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CouchDebrief.App.ViewModels;

/// <summary>A take to share: the coach's words and one line on the game. Only the scoreboard, never a player name.</summary>
public sealed record SharedTake(string Take, string Game);

/// <summary>Getting a take out of the app: copy it as text, or save it as a picture card.</summary>
public partial class MainViewModel
{
    /// <summary>Puts text on the clipboard. The window wires it.</summary>
    public Func<string, Task>? CopyText { get; set; }
    /// <summary>Renders the card and asks where to save it. The window wires it.</summary>
    public Func<SharedTake, Task>? SaveTakeImage { get; set; }
    /// <summary>The "Copied" flash lasts this long.</summary>
    public TimeSpan CopiedFor { get; init; } = TimeSpan.FromSeconds(2);

    [ObservableProperty] public partial string CopyTakeLabel { get; private set; } = "Copy";

    /// <summary>What the hero bubble is saying, when it is the coach's own AI line about a game or the session.</summary>
    public SharedTake? HeroShare => HeroSums ? new(SummaryTake, $"{When}: {SummaryRecord}")
        : HeroTakes && Latest is { } l ? Share(l) : null;
    public bool HeroCanShare => HeroShare is not null;

    static SharedTake? Share(ReplayEntry e) => e is { HasTake: true, Game: { } g }
        ? new(e.Take, $"{(g.Result == "W" ? "Win" : "Loss")} {g.Score.Replace('-', '–')}" + (e.HasVs ? $" · {e.Verdict}" : ""))
        : null;

    /// <summary>The text that goes on the clipboard: the take in quotes, the game, and where it came from.</summary>
    public static string ShareText(SharedTake s) => $"“{s.Take}”\n{s.Game}\nCouch Debrief, couchdebrief.com";

    [RelayCommand]
    async Task CopyTake(ReplayEntry? entry)
    {
        if ((entry is null ? HeroShare : Share(entry)) is not { } s || CopyText is null) return;
        await CopyText(ShareText(s));
        CopyTakeLabel = "Copied";
        await Wait(CopiedFor, default);
        CopyTakeLabel = "Copy";
    }

    [RelayCommand]
    Task SaveTake(ReplayEntry? entry) =>
        (entry is null ? HeroShare : Share(entry)) is { } s && SaveTakeImage is not null ? SaveTakeImage(s) : Task.CompletedTask;
}
