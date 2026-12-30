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
    /// Off when Windows animations are off, and in headless screenshots so a frame never catches a take mid-fade. Off, John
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

    /// <summary>Fades cost a running game frames: they are off until it closes.</summary>
    void SetMotion(bool gameRunning) => Scroll.Classes.Set("motion", Motion && !gameRunning);

    Key? _held;

    /// <summary>One press is one answer: "Set it up" turns into "Turn it on" under a held Enter, which would answer a question nobody has read.</summary>
    void OnKeyHeld(object? sender, KeyEventArgs e)
    {
        if (e.Key == _held && e.Key is (Key.Enter or Key.Space) && e.Source is Button { DataContext: ConcededRow }) e.Handled = true;
        _held = e.Key;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not MainViewModel vm) return;
        SetMotion(vm.GameRunning);
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.GameRunning)) SetMotion(vm.GameRunning); };
        // After the layout pass that opens the list, so the whole card counts.
        vm.ConcededShown += entry => Dispatcher.UIThread.Post(() => ShowConceded(entry), DispatcherPriority.Background);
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
            using var card = ShareCard.Render(take, vm.Settings.CoachVariant, vm.Settings.CoachTone, vm.CoachName);
            await using var stream = await file.OpenWriteAsync();
            card.Save(stream, new PngBitmapEncoderOptions());
        };
    }

    /// <summary>Scrolls a game's card into sight and hands the focus to its list, so the next Tab goes on from there.</summary>
    void ShowConceded(ReplayEntry entry)
    {
        if (this.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("cushion") && b.DataContext == entry) is not { } card) return;
        var byKeyboard = FocusManager?.GetFocusedElement() is Control c && c.Classes.Contains(":focus-visible");
        card.GetVisualDescendants().OfType<ToggleButton>().First().Focus(byKeyboard ? NavigationMethod.Tab : NavigationMethod.Unspecified);
        card.BringIntoView();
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

    bool _saidByKeyboard;
    void OnSaidGotFocus(object? sender, FocusChangedEventArgs e) => _saidByKeyboard = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;

    /// <summary>An answer took the bubble from under a keyboard player's focus.</summary>
    void OnSaidLostFocus(object? sender, FocusChangedEventArgs e) { if (_saidByKeyboard && !Said.IsEffectivelyVisible) Ask.TakeFocus(); }

    /// <summary>The window was closed by the player and went to the tray.</summary>
    public event Action? HiddenToTray;

    // Closing hides to the tray; Quit lives in the tray menu.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!e.IsProgrammatic) { e.Cancel = true; Hide(); HiddenToTray?.Invoke(); }
        base.OnClosing(e);
    }
}
