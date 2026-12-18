using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Styling;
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
        // "Which one is you?" and the sign-in code card fade in and rise 8 px over 200 ms when they open; closing is at once.
        Styles.Add(Appear("reveal", 200, rise: 8));
        // The signed-in row fades in over 200 ms; errors and "signed out when you save" over 240 ms. No shake.
        Styles.Add(Appear("fade", 200));
        Styles.Add(Appear("fade-slow", 240));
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
        if (DataContext is SettingsViewModel vm) vm.CopyText = text => _ = Clipboard?.SetTextAsync(text);
    }

    /// <summary>Closing the window mid sign-in stops it: no polling GitHub for a window that is gone.</summary>
    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        (DataContext as SettingsViewModel)?.StopSignIn();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Esc closes the list without a change (unsure keeps it open: it is the question).
        if (e.Key == Key.Escape && DataContext is SettingsViewModel { PickerOpen: true } vm) { vm.ClosePickerCommand.Execute(null); e.Handled = true; }
        base.OnKeyDown(e);
    }
}
