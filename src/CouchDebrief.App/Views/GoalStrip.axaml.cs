using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace CouchDebrief.App.Views;

public partial class GoalStrip : UserControl
{
    public GoalStrip()
    {
        InitializeComponent();
        AddHandler(Button.ClickEvent, KeepFocus);
    }

    /// <summary>Most buttons here go away when pressed. From the keyboard, the first control of what took their place gets the focus, or Tab would start over at the top of the window.</summary>
    void KeepFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button pressed || !pressed.Classes.Contains(":focus-visible")) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!pressed.IsEffectivelyVisible)
                this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible)?.Focus(NavigationMethod.Tab);
        });
    }
}
