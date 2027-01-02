using Avalonia.Animation.Easings;

namespace CouchDebrief.App.John;

/// <summary>Keyframes as the approved page has them: a flat list of a percent and its values, again and again.</summary>
sealed class Keyframes(int values, double[] list, Easing? between = null)
{
    /// <summary>The curves of the page (CSS cubic-bezier); Css is the one a page uses when it names none.</summary>
    public static readonly Easing Css = new SplineEasing(.25, .1, .25, 1), Turn = new SplineEasing(.45, .05, .25, 1), Clear = new SplineEasing(.3, 0, .3, 1), Lift = new SplineEasing(.3, 0, .2, 1);

    /// <summary>One value at <paramref name="percent"/> of the loop.</summary>
    public double At(double percent, int value = 0)
    {
        var row = values + 1;
        var i = 0;
        while (i + 2 * row < list.Length && list[i + row] <= percent) i += row;
        var u = Math.Clamp((percent - list[i]) / (list[i + row] - list[i]), 0, 1);
        if (between is not null) u = between.Ease(u);
        return list[i + 1 + value] + (list[i + row + 1 + value] - list[i + 1 + value]) * u;
    }
}

/// <summary>A value on its way: from where it was, after a wait, along a curve.</summary>
readonly record struct Way(double From, double To, double Start, double Ms, Easing Curve)
{
    public double At(double now) => now >= Start + Ms ? To : now <= Start ? From : From + (To - From) * Curve.Ease((now - Start) / Ms);
    public bool Over(double now) => now >= Start + Ms;
    public static Way Stays(double value) => new(value, value, 0, 0, Keyframes.Css);
}
