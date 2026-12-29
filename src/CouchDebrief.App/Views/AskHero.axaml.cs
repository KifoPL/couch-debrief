using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CouchDebrief.App.ViewModels;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.Views;

/// <summary>Asking the coach: the question field under his bubble, and the last answer in it.</summary>
public partial class AskHero : UserControl
{
    public AskHero() => InitializeComponent();

    /// <summary>The length limit can cut an emoji in two; the half goes. Below the limit it stays: Windows can bring the two halves one after the other.</summary>
    void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (Box.Text is { Length: MainViewModel.MaxQuestion } text && CoachPrompt.OnlyCharacters(text) is var whole && whole != text) Box.Text = whole;
    }

    /// <summary>His take goes out of the bubble with the focus on one of its links: "Back to ..." has it then, which brings the take back.</summary>
    internal void TakeFocus() => Dispatcher.UIThread.Post(() =>
    {
        if (Back.IsEffectivelyVisible && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Control { IsEffectivelyVisible: true }) Back.Focus(NavigationMethod.Tab);
    });

    /// <summary>"Try again", the arrow and "Back to ..." go away or off when pressed: a keyboard player goes on in the field (without one, at "Back to ...") instead of losing the focus.</summary>
    void OnPressed(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button pressed || !pressed.Classes.Contains(":focus-visible")) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!pressed.IsEffectivelyVisible || !pressed.IsEffectivelyEnabled) (Box.IsEffectivelyVisible ? (InputElement)Box : Back).Focus(NavigationMethod.Tab);
        });
    }
}
