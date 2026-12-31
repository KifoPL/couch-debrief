using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App.Views;

public partial class MainWindow : Window
{
    /// <summary>
    /// Off when Windows animations are off, and in headless screenshots. Off, John
    /// holds the static pose of his state and nothing loops.
    /// </summary>
    public static bool Motion { get; set; } = true;

    public MainWindow()
    {
        InitializeComponent();
        SetMotion(gameRunning: false);
        AddHandler(KeyDownEvent, OnKeyHeld, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, _) => _held = null, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => _held = null; // the key can come up in another window
    }

    /// <summary>Only the chevron turns. It costs a running game frames, so it is off until that closes.</summary>
    void SetMotion(bool gameRunning) => Scroll.Classes.Set("motion", Motion && !gameRunning);

    Key? _held;
    object? _heldOn;

    /// <summary>One press is one answer: "Set it up" turns into "Turn it on" under a held Enter, which would answer a question nobody has read.
    /// The same where a press passes the focus on: a held key presses only what it was pressed on.</summary>
    void OnKeyHeld(object? sender, KeyEventArgs e)
    {
        if (e.Key != _held) _heldOn = e.Source;
        else if (e.Key is (Key.Enter or Key.Space) && e.Source is Button b && (b.DataContext is ConcededRow || b != _heldOn)) e.Handled = true;
        _held = e.Key;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not MainViewModel vm) return;
        SetMotion(vm.GameRunning);
        Icon = CoachArt.Icon(vm.Settings.Coach);
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Settings)) Icon = CoachArt.Icon(vm.Settings.Coach); };
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.GameRunning)) SetMotion(vm.GameRunning); };
        // After the layout pass that shows the dashboard and opens the list, so the whole card counts.
        vm.ConcededShown += entry =>
        {
            var byKeyboard = FocusManager?.GetFocusedElement() is Control c && c.Classes.Contains(":focus-visible"); // now: the link goes away with its view
            Dispatcher.UIThread.Post(() => ShowConceded(entry, byKeyboard), DispatcherPriority.Background);
        };
        vm.CopyText = text => Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
        vm.SaveTakeImage = async take =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the take as a picture",
                SuggestedFileName = $"couch-debrief-take-{DateTime.Now:yyyy-MM-dd-HHmm}.png",
                DefaultExtension = "png",
                FileTypeChoices = [FilePickerFileTypes.ImagePng],
            });
            if (file is null) return;
            using var card = ShareCard.Render(take, vm.Settings.Coach, vm.CoachName);
            await using var stream = await file.OpenWriteAsync();
            card.Save(stream, new PngBitmapEncoderOptions());
        };
    }

    /// <summary>Scrolls a game's card into sight and hands the focus to its list, so the next Tab goes on from there.</summary>
    void ShowConceded(ReplayEntry entry, bool byKeyboard)
    {
        if (this.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("cushion") && b.DataContext == entry) is not { } card) return;
        card.GetVisualDescendants().OfType<ToggleButton>().First().Focus(byKeyboard ? NavigationMethod.Tab : NavigationMethod.Unspecified);
        card.BringIntoView();
    }

    /// <summary>The goal line goes away with the conversation: its focus goes on to the goal on the dashboard, or to the way back while that has nothing to press.</summary>
    void OnGoalLine(object? sender, RoutedEventArgs e)
    {
        var byKeyboard = ((Control)sender!).Classes.Contains(":focus-visible");
        Dispatcher.UIThread.Post(() =>
        {
            var next = GoalPart.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible) ?? Switch;
            next.Focus(byKeyboard ? NavigationMethod.Tab : NavigationMethod.Unspecified);
            GoalPart.BringIntoView();
        }, DispatcherPriority.Background);
    }

    /// <summary>An answer that takes its own link away hands the focus back to the goal's "Show me".</summary>
    void OnShowMeAnswered(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ConcededRow row } answer) return;
        var byKeyboard = answer.Classes.Contains(":focus-visible");
        Dispatcher.UIThread.Post(() =>
        {
            if (answer.IsEffectivelyVisible) return;
            this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("showme") && b.DataContext == row)
                ?.Focus(byKeyboard ? NavigationMethod.Tab : NavigationMethod.Unspecified);
        });
    }

    /// <summary>The window was closed by the player and went to the tray.</summary>
    public event Action? HiddenToTray;

    // Closing hides to the tray; Quit lives in the tray menu.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!e.IsProgrammatic) { e.Cancel = true; Hide(); HiddenToTray?.Invoke(); }
        base.OnClosing(e);
    }
}
