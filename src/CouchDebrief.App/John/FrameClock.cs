using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace CouchDebrief.App.John;

/// <summary>One 16 ms timer for all moving coaches of a window. It runs only while one of them moves.</summary>
public sealed class FrameClock
{
    static readonly ConditionalWeakTable<Window, FrameClock> Clocks = [];
    public static FrameClock Of(Window window) => Clocks.GetValue(window, _ => new());

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly List<JohnView> _views = [];

    public bool Running => _timer.IsEnabled;

    FrameClock() => _timer.Tick += (_, _) => { foreach (var v in _views.ToArray()) v.Tick(); };

    internal void Add(JohnView view)
    {
        _views.Add(view);
        _timer.Start();
    }

    internal void Remove(JohnView view)
    {
        if (_views.Remove(view) && _views.Count == 0) _timer.Stop();
    }
}
