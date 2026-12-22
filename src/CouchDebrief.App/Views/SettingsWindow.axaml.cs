using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App.Views;

public partial class SettingsWindow : Window
{
    /// <summary>Off for headless screenshots, so a frame never catches the list mid-reveal.</summary>
    public static bool Motion { get; set; } = true;

    public SettingsWindow()
    {
        InitializeComponent();
        if (!Motion) return;
        // "Which one is you?" fades in and rises 8 px over 200 ms when it opens; closing is at once.
        Styles.Add(Appear("reveal", 200, rise: 8));
        // A plan sign-in's states (button, waiting, signed in) swap with a 160 ms fade, no rise. No shake.
        Styles.Add(Appear("swap", 160));
    }

    /// <summary>A StackPanel of class <paramref name="cls"/> animates its child StackPanel in each time the child turns visible.
    /// With a rise, the child needs a TranslateTransform.</summary>
    static Style Appear(string cls, int ms, double rise = 0)
    {
        KeyFrame Frame(double cue, double opacity, double y)
        {
            var frame = new KeyFrame { Cue = new Cue(cue), Setters = { new Setter(OpacityProperty, opacity) } };
            if (rise != 0) frame.Setters.Add(new Setter(TranslateTransform.YProperty, y));
            return frame;
        }
        return new Style(x => x.OfType<StackPanel>().Class(cls).Child().OfType<StackPanel>().PropertyEquals(IsVisibleProperty, true))
        {
            Animations =
            {
                new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(ms), Easing = new CubicEaseOut(),
                    Children = { Frame(0, 0, rise), Frame(1, 1, 0) },
                },
            },
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        // The device code goes to the real clipboard.
        if (DataContext is not SettingsViewModel vm) return;
        vm.CopyText = text => _ = Clipboard?.SetTextAsync(text);
        vm.PickFolder = async () =>
        {
            var start = Directory.Exists(vm.ReplayFolder) ? await StorageProvider.TryGetFolderFromPathAsync(vm.ReplayFolder) : null;
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Replay folder", SuggestedStartLocation = start });
            return picked is [var folder, ..] ? folder.TryGetLocalPath() : null;
        };
    }

    /// <summary>Scrolls to the AI coach section and focuses its first choice: Settings opened from "Set up the coach".</summary>
    public void ShowCoach() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        CoachSection.BringIntoView();
        CoachSection.GetVisualDescendants().OfType<RadioButton>().FirstOrDefault()?.Focus(NavigationMethod.Tab);
    }, Avalonia.Threading.DispatcherPriority.Loaded);

    /// <summary>Closing the window mid sign-in stops it: no polling GitHub for a window that is gone. A Copilot download goes on.</summary>
    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        (DataContext as SettingsViewModel)?.Closed();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Esc closes the list without a change (unsure keeps it open: it is the question).
        if (e.Key == Key.Escape && DataContext is SettingsViewModel { PickerOpen: true } vm) { vm.ClosePickerCommand.Execute(null); e.Handled = true; }
        base.OnKeyDown(e);
    }
}
