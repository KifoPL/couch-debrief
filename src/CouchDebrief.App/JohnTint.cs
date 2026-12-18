using Avalonia.Data.Converters;
using Avalonia.Platform;
using CouchDebrief.Core;

namespace CouchDebrief.App;

/// <summary>
/// The coach tone shifts John's colours slightly everywhere he appears: the SVG is read once per tone and its John
/// colours are swapped before Svg.Skia sees it. Honest is the drawn look. The tone portraits in Settings keep their own colours.
/// </summary>
public static class JohnTint
{
    /// <summary>John's shell and shade → the tone's, from the artist's "Tone tints" table. Honest is the drawn look.</summary>
    static readonly Dictionary<CoachTone, (string From, string To)[]> Pairs = new()
    {
        [CoachTone.Gentle] = [("#FF5B3A", "#FF8468"), ("#D43D22", "#E25C48")],
        [CoachTone.Honest] = [],
        [CoachTone.Savage] = [("#FF5B3A", "#EE3D2A"), ("#D43D22", "#BC2618")],
    };

    static readonly Dictionary<(string, CoachTone), string> Cache = [];

    /// <summary>The SVG markup of an app asset (e.g. /Assets/john/john.svg) in the tone's colours.</summary>
    public static string Load(string asset, CoachTone tone)
    {
        if (Cache.TryGetValue((asset, tone), out var hit)) return hit;
        using var reader = new StreamReader(AssetLoader.Open(new Uri($"avares://CouchDebrief{asset}")));
        var svg = reader.ReadToEnd();
        foreach (var (from, to) in Pairs[tone]) svg = svg.Replace(from, to, StringComparison.OrdinalIgnoreCase); // no target is another pair's source
        return Cache[(asset, tone)] = svg;
    }

    /// <summary>MultiBinding: [asset path, CoachTone] → tinted SVG markup for <c>Svg.Source</c>; updates live when either changes.</summary>
    public static readonly IMultiValueConverter Converter = new FuncMultiValueConverter<object?, string?>(values =>
    {
        var v = values.ToList();
        return v is [string asset, CoachTone tone] ? Load(asset, tone) : null;
    });
}
