using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.Views;

/// <summary>Asking the coach: the question field at the bottom of the conversation.</summary>
public partial class AskHero : UserControl
{
    public AskHero() => InitializeComponent();

    /// <summary>Where the focus goes when it is passed on to here: the field, or the way to set up an AI.</summary>
    internal Control? Entry => Box.IsEffectivelyVisible ? Box : this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible);

    /// <summary>The length limit can cut an emoji in two; the half goes. Below the limit it stays: Windows can bring the two halves one after the other.</summary>
    void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (Box.Text is { Length: MainViewModel.MaxQuestion } text && CoachPrompt.OnlyCharacters(text) is var whole && whole != text) Box.Text = whole;
    }

    /// <summary>The arrow goes off when pressed, and a link next to an error goes away: a keyboard player goes on in the field instead of losing the focus.</summary>
    internal void OnPressed(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button pressed || !pressed.Classes.Contains(":focus-visible")) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!pressed.IsEffectivelyVisible || !pressed.IsEffectivelyEnabled) Box.Focus(NavigationMethod.Tab);
        });
    }
}
