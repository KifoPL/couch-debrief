using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace CouchDebrief.App.John;

/// <summary>Something that draws frames while it moves.</summary>
internal interface IFramed { void Tick(); }

/// <summary>One 16 ms timer for all that moves in a window: the coaches, their bubbles and the keyboard. It runs only while one of them moves.</summary>
public sealed class FrameClock
{
    static readonly ConditionalWeakTable<Window, FrameClock> Clocks = [];
    public static FrameClock Of(Window window) => Clocks.GetValue(window, _ => new());

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly List<IFramed> _views = [];

    public bool Running => _timer.IsEnabled;
    internal IReadOnlyList<IFramed> Moving => _views;

    /// <summary>What the bubbles and the keyboard go by; tests bring their own.</summary>
    internal static TimeProvider Time { get; set; } = TimeProvider.System;
    internal static double Now => Time.GetElapsedTime(0).TotalMilliseconds;

    FrameClock() => _timer.Tick += (_, _) => Tick();
    internal void Tick() { foreach (var v in _views.ToArray()) v.Tick(); }

    internal void Add(IFramed view)
    {
        if (_views.Contains(view)) return;
        _views.Add(view);
        _timer.Start();
    }

    internal void Remove(IFramed view)
    {
        if (_views.Remove(view) && _views.Count == 0) _timer.Stop();
    }
}
