using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using static CouchDebrief.Tests.AskFixture;

namespace CouchDebrief.Tests;

/// <summary>The question field and the answers in the real window (issue #109), by keyboard, and the coach's font.</summary>
[Collection(HeadlessUi.Name)]
public class AskJohnScreenshotTests
{
    static Task Still(Action body) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try { body(); }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    static MainViewModel Shown(bool running = false, Settings? settings = null, bool games = true, bool saved = true, string? take = null) =>
        Vm(running, settings, games, saved, take, () => Dispatcher.UIThread.RunJobs());

    static void Settle(Window w) { for (var i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); } }

    static MainWindow Open(MainViewModel vm, double width = 960, double height = 680)
    {
        var w = new MainWindow { DataContext = vm, Width = width, Height = height };
        w.Show(); w.Activate(); Settle(w);
        return w;
    }

    static TextBox Box(Window w) => w.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "Box");
    static Button Labelled(Window w, string label) => w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && (b.Content as string == label || AutomationProperties.GetName(b) == label));

    static void Press(Window w, PhysicalKey key)
    {
        w.KeyPressQwerty(key, RawInputModifiers.None); w.KeyReleaseQwerty(key, RawInputModifiers.None);
        Settle(w);
    }

    static void Type(Window w, string text) { Box(w).Focus(); w.KeyTextInput(text); Settle(w); }
    static void Ask(Window w, string question) { Type(w, question); Press(w, PhysicalKey.Enter); }
    static void Never(MainViewModel vm) => vm.AskQuestion = (_, _, _) => new TaskCompletionSource<string>().Task;

    static readonly (string Name, Func<MainViewModel> Vm, Action<Window, MainViewModel> Do)[] Stages =
    [
        ("01-idle", () => Shown(), (_, _) => { }),
        ("02-typing", () => Shown(), (w, _) => Type(w, GoalsAgainst)),
        ("03-waiting", () => Shown(), (w, vm) => { Never(vm); Ask(w, GoalsAgainst); }),
        ("04-answer", () => Shown(), (w, _) => Ask(w, GoalsAgainst)),
        ("05-follow-up", () => Shown(), (w, _) => { Ask(w, GoalsAgainst); Ask(w, OnMe); }),
        ("06-not-in-the-data", () => Shown(), (w, _) => { Ask(w, GoalsAgainst); Ask(w, Who); }),
        ("07-long-answer", () => Shown(), (w, _) => { Ask(w, GoalsAgainst); Ask(w, OnMe); Ask(w, Week); }),
        ("08-ai-error", () => Shown(), (w, vm) => { vm.AskQuestion = (_, _, _) => throw new CoachTakeException(TakeState.Failed); Ask(w, GoalsAgainst); }),
        ("09-no-ai", () => Shown(settings: new Settings { SaveReminderAsked = true }, saved: false), (_, _) => { }),
        ("10-no-games", () => Shown(games: false), (_, _) => { }),
        ("11-polish-long", () => Shown(), (w, _) => Ask(w, Polish)),
        ("12-game-running", () => Shown(running: true), (_, _) => { }),
        ("13-game-running-waiting", () => Shown(running: true), (w, vm) => { Never(vm); Ask(w, GoalsAgainst); }),
        ("14-polish-take", () => Shown(take: PolishTake), (_, _) => { }),
        ("15-goals-show-me", () => Shown(running: true), (_, vm) => vm.SeeConcededCommand.Execute(null)),
        ("16-answer-and-show-me", () => Shown(), (w, vm) => { Ask(w, GoalsAgainst); vm.Latest!.ConcededOpen = true; vm.Latest.ConcededRows[1].Show = ShowMeState.NotSetUp; }),
        ("17-in-match-show-me", () => Shown(running: true), (w, vm) => { vm.InMatch = true; Ask(w, GoalsAgainst); vm.Latest!.ConcededOpen = true; }),
        ("19-plan-used-up", () => Shown(settings: new Settings { UseChatGpt = true, ChatGptTokenProtected = "x", ChatGptPlanUsage = true, SaveReminderAsked = true }), (w, vm) =>
        {
            vm.AskQuestion = (_, _, _) => throw new CoachTakeException(TakeState.UsedUp);
            Ask(w, GoalsAgainst);
            Assert.True(Labelled(w, "Manage usage").Bounds.Width > 0 && Labelled(w, "Use an API key").Bounds.Width > 0);
        }),
        ("20-copilot-missing", () => Shown(settings: new Settings { UseCopilot = true, CopilotTokenProtected = "x", CopilotDownloadDeclined = true, SaveReminderAsked = true }), (w, vm) =>
        {
            vm.AskQuestion = (_, _, _) => { vm.Runtime.Declined = true; vm.Runtime.Stage = RuntimeStage.Missing; throw new CoachTakeException(TakeState.NoRuntime); };
            Ask(w, GoalsAgainst);
        }),
        ("18-longest-of-both", () => Shown(), (w, vm) =>
        {
            vm.AskQuestion = (_, _, _) => Task.FromResult(new string('W', 600));
            Ask(w, new string('W', 400));
            Assert.Equal(300, vm.Turn!.Question.Length); // the field takes no more
        }),
    ];

    /// <summary>Every stage at the usual and the narrowest width, and whole: no text leaves the window or is cut.</summary>
    [Fact]
    public Task Every_stage_renders() => Still(() =>
    {
        foreach (var (name, make, act) in Stages)
            foreach (var (width, height) in new[] { (960.0, 680.0), (720.0, 680.0), (960.0, 1500.0), (720.0, 1700.0) })
            {
                var vm = make();
                var w = Open(vm, width, height);
                act(w, vm);
                Settle(w);
                foreach (var t in w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0 && t.FindAncestorOfType<TextBox>() is null))
                {
                    Assert.True(t.TranslatePoint(new(t.Bounds.Width, 0), w)!.Value.X <= width + 0.5, $"{name} {width}: \"{t.Text}\" runs out");
                    Assert.True(t.Bounds.Height >= t.DesiredSize.Height - t.Margin.Top - t.Margin.Bottom - 0.5, $"{name} {width}: \"{t.Text}\" clipped");
                }
                if (vm.Turn is { Answered: true })
                {
                    var answer = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("answer"));
                    Assert.True(answer.TranslatePoint(new(0, answer.Bounds.Height), w)!.Value.Y <= height || name.StartsWith("18", StringComparison.Ordinal), $"{name} {width}: the answer ends under the fold");
                }
                if (name.Contains("show-me") && height > 700) Assert.Equal(4, w.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("showme") && b.IsEffectivelyVisible));
                ScreenshotTests.Keep(w, $"ask-{name}-{width}x{height}");
                w.Close();
            }
    });

    [Fact]
    public Task Type_send_and_retry_work_by_keyboard() => Still(() =>
    {
        var vm = Shown();
        var asked = new List<string>();
        var fail = true;
        vm.AskQuestion = (q, _, _) => { asked.Add(q); return fail ? throw new CoachTakeException(TakeState.Failed) : Task.FromResult("ok"); };
        var w = Open(vm);
        Assert.False(Box(w).IsFocused); // never by itself
        for (var i = 0; i < 12 && !Box(w).IsFocused; i++) Press(w, PhysicalKey.Tab);
        Assert.True(Box(w).IsFocused);
        Assert.Equal("Ask John about your games", AutomationProperties.GetName(Box(w)));
        Assert.False(Labelled(w, "Ask").IsEffectivelyEnabled);

        Press(w, PhysicalKey.Enter);
        Assert.Empty(asked);
        w.KeyTextInput(GoalsAgainst); Settle(w);
        Press(w, PhysicalKey.Tab);
        Assert.True(Labelled(w, "Ask").IsFocused);
        Press(w, PhysicalKey.Space);
        Assert.Equal([GoalsAgainst], asked);
        Assert.True(Box(w).IsFocused); // the arrow went off: the focus stays here

        fail = false;
        for (var i = 0; i < 40 && !Labelled(w, "Try again").IsFocused; i++) Press(w, PhysicalKey.Tab);
        Press(w, PhysicalKey.Enter);
        Assert.Equal([GoalsAgainst, GoalsAgainst], asked);
        Assert.True(vm.Turn!.Answered);
        Assert.True(Box(w).IsFocused);
        w.Close();
    });

    [Fact]
    public Task A_double_enter_sends_once_and_what_is_typed_meanwhile_stays() => Still(() =>
    {
        var vm = Shown();
        var calls = 0;
        vm.AskQuestion = (_, _, _) => { calls++; return new TaskCompletionSource<string>().Task; };
        var w = Open(vm);
        Ask(w, GoalsAgainst);
        Press(w, PhysicalKey.Enter);
        w.KeyTextInput(OnMe); Settle(w);
        Press(w, PhysicalKey.Enter);
        Assert.Equal((1, OnMe), (calls, Box(w).Text));
        w.Close();
    });

    /// <summary>The answer opens the bubble again after "Back to ...", and leaves the focus and the typed text where they are.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public Task An_answer_or_an_error_after_Back_opens_the_bubble_and_steals_nothing(bool answers) => Still(() =>
    {
        foreach (var at in new[] { "Settings", "Copy the take", "Box" })
        {
            var vm = Shown();
            var wait = new TaskCompletionSource<string>();
            vm.AskQuestion = (_, _, _) => wait.Task;
            var w = Open(vm);
            Ask(w, GoalsAgainst);
            vm.LeaveTalkCommand.Execute(null); Settle(w);
            if (at == "Box") Type(w, OnMe); else { vm.Question = OnMe; Labelled(w, at).Focus(NavigationMethod.Tab); Settle(w); }
            if (answers) wait.SetResult("ok"); else wait.SetException(new CoachTakeException(TakeState.Failed));
            Settle(w);
            Assert.Equal((true, OnMe), (vm.TalkOpen, Box(w).Text));
            var focused = w.FocusManager!.GetFocusedElement() as Control;
            Assert.True(at switch { "Settings" => focused == Labelled(w, "Settings"), "Box" => focused == Box(w), _ => focused == Labelled(w, "Back to the session") }, $"{at}: {focused}");
            w.Close();
        }
    });

    /// <summary>With animations on, as in the app: no bar, no blinking caret and no fade behind a running game; all of them when it is closed.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public Task Nothing_animates_while_the_game_runs(bool running) => ScreenshotTests.Session.Dispatch(() =>
    {
        var vm = Shown(running);
        var wait = new TaskCompletionSource<string>();
        vm.AskQuestion = (_, _, _) => wait.Task;
        var w = Open(vm);
        Ask(w, GoalsAgainst);
        var ask = w.GetVisualDescendants().OfType<AskHero>().Single();
        Assert.Equal(!running, ask.GetVisualDescendants().OfType<ProgressBar>().Any(b => b.IsEffectivelyVisible && b.IsIndeterminate));
        var presenter = Box(w).GetVisualDescendants().OfType<TextPresenter>().Single();
        var timer = (DispatcherTimer?)typeof(TextPresenter).GetField("_caretTimer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(presenter);
        Assert.Equal(!running, timer is { IsEnabled: true });
        wait.SetResult("ok");
        Settle(w);
        Assert.Equal(!running, ask.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("answer")).Classes.Contains("in"));
        w.Close();
    }, CancellationToken.None);

    // ---- The coach's font ----

    /// <summary>Every font the laid-out text really uses, and whether a letter has no glyph.</summary>
    static (string Fonts, bool Missing) Drawn(TextBlock t)
    {
        var runs = t.TextLayout.TextLines.SelectMany(l => l.TextRuns).OfType<ShapedTextRun>().ToList();
        return (string.Join(",", runs.Select(r => r.GlyphRun.GlyphTypeface.FamilyName).Distinct()), runs.Any(r => r.ShapedBuffer.Any(g => g.GlyphIndex == 0)));
    }

    [Theory]
    [InlineData("Ą Ć Ę Ł Ń Ó Ś Ź Ż ą ć ę ł ń ó ś ź ż", "Fredoka")]
    [InlineData(PolishTake, "Fredoka")]
    [InlineData("Příliš žluťoučký kůň", "Fredoka")]
    [InlineData("Și un ț", "Inter Medium")]
    [InlineData("Ты был последним", "Inter Medium")]
    public Task His_text_uses_one_font_and_a_screen_reader_gets_whole_letters(string text, string font) => Still(() =>
    {
        foreach (var given in new[] { text, text.Normalize(NormalizationForm.FormD) })
        {
            var t = new TextBlock { [JohnText.TextProperty] = given, FontSize = 22 };
            var w = new Window { Content = t, Width = 960, Height = 200 };
            w.Show(); Settle(w);
            Assert.Equal((font, false), Drawn(t));
            Assert.Equal(text, AutomationProperties.GetName(t));
            w.Close();
        }
    });

    [Fact]
    public Task Half_an_emoji_or_no_character_does_not_throw() => Still(() => Assert.Equal("ab", new TextBlock { [JohnText.TextProperty] = "a\ud83d\uFFFEb" }.Text));

    [Fact]
    public Task Every_place_with_his_words_or_a_name_uses_one_font() => Still(() =>
    {
        var vm = Shown(take: PolishTake);
        var w = Open(vm);
        One(w, PolishTake);
        string? copied = null;
        vm.CopyText = t => { copied = t; return Task.CompletedTask; };
        vm.CopyTakeCommand.Execute(null);
        Assert.Contains(PolishTake, copied);
        Assert.True(copied!.IsNormalized());
        Ask(w, Polish);
        One(w, Answer(Polish));
        Assert.True(vm.Turn!.Answer.IsNormalized()); // taken apart for drawing only
        w.Close();

        var goal = GoalFixture.Running(played: 15, ask: (_, _) => Task.FromResult("Źle, ciągle tracę piłkę."));
        w = Open(goal);
        One(w, "Źle, ciągle tracę piłkę.");
        w.Close();

        var settings = new SettingsViewModel(new Settings { PlayerId = "epic:k", PlayerName = "Śnieżek", CoachFirstName = "Łucję" });
        settings.SetPlayers([new("epic:k", "Śnieżek", "Epic", 14, 15), new("s", "Żądło", "Steam", 11, 15)], "epic:k");
        var s = new SettingsWindow { DataContext = settings };
        s.Show(); Settle(s);
        One(s, "Śnieżek");
        One(s, "Łucję");
        settings.NotMeCommand.Execute(null);
        Settle(s);
        One(s, "Żądło");
        s.Close();
        foreach (var other in new[] { CoachVariant.She, CoachVariant.They })
        {
            s = new SettingsWindow { DataContext = new SettingsViewModel(new Settings { CoachVariant = other, CoachFirstName = "Łucję" }) };
            s.Show(); Settle(s);
            One(s, "Łucję");
            s.Close();
        }

        static void One(Window w, string text)
        {
            var t = w.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Text?.Normalize() == text);
            Assert.Equal(("Fredoka", false), Drawn(t));
            Assert.Equal(text, AutomationProperties.GetName(t));
        }
    });

    /// <summary>The picture is drawn outside a window, where the theme gives no font.</summary>
    [Fact]
    public Task The_share_image_uses_only_fredoka_and_inter() => Still(() =>
    {
        var card = ShareCard.Build(new(PolishTake, "Loss 1–4 · ↓ Worse"), CoachVariant.He, CoachTone.Honest, "Paweł Śledź Debrief");
        var texts = card.GetVisualDescendants().OfType<TextBlock>().ToList();
        Assert.Equal(4, texts.Count);
        Assert.All(texts, t => Assert.Matches("^(Fredoka|Inter[ A-Za-z]*)$", Drawn(t).Fonts));
        Assert.All(texts, t => Assert.False(Drawn(t).Missing));
        if (Environment.GetEnvironmentVariable("SCREENSHOT_DIR") is not { Length: > 0 } dir) return;
        using var image = ShareCard.Render(new(PolishTake, "Loss 1–4 · ↓ Worse"), CoachVariant.He, CoachTone.Honest, "Paweł Śledź Debrief");
        image.Save(Path.Combine(dir, "ask-share-image-polish.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    });
}
