using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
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
        // "Which one is you?" fades in and rises 8 px over 200 ms when it opens; picking closes it at once.
        if (Motion)
            Styles.Add(new Style(x => x.OfType<StackPanel>().Class("reveal").Child().OfType<StackPanel>().PropertyEquals(IsVisibleProperty, true))
            {
                Animations =
                {
                    new Animation
                    {
                        Duration = TimeSpan.FromMilliseconds(200), Easing = new CubicEaseOut(),
                        Children =
                        {
                            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.0), new Setter(TranslateTransform.YProperty, 8.0) } },
                            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0), new Setter(TranslateTransform.YProperty, 0.0) } },
                        },
                    },
                },
            });
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Esc closes the list without a change (unsure keeps it open: it is the question).
        if (e.Key == Key.Escape && DataContext is SettingsViewModel { PickerOpen: true } vm) { vm.ClosePickerCommand.Execute(null); e.Handled = true; }
        base.OnKeyDown(e);
    }
}
