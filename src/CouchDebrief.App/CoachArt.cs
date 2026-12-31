using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Platform;
using CouchDebrief.App.John;
using CouchDebrief.Core;

namespace CouchDebrief.App;

/// <summary>
/// Each coach's still pictures: <c>Assets/john/&lt;coach&gt;/</c> with John's file names, John's own right in <c>Assets/john/</c>.
/// A file a coach does not have falls back to John's, so a missing drawing never leaves a hole.
/// </summary>
public static class CoachArt
{
    static readonly Dictionary<string, string> Loaded = [];
    static readonly Dictionary<CoachId, WindowIcon> Icons = [];

    /// <summary>The asset path of a file for this coach, e.g. (Yuki, "john-face.svg") → /Assets/john/yuki/john-face.svg.</summary>
    public static string Path(CoachId coach, string file)
    {
        var own = $"/Assets/john/{coach.ToString().ToLowerInvariant()}/{file}";
        return coach != CoachId.John && AssetLoader.Exists(new Uri($"avares://CouchDebrief{own}")) ? own : $"/Assets/john/{file}";
    }

    /// <summary>The SVG markup of a file for this coach.</summary>
    public static string Load(CoachId coach, string file)
    {
        var path = Path(coach, file);
        if (Loaded.TryGetValue(path, out var hit)) return hit;
        using var reader = new StreamReader(AssetLoader.Open(new Uri($"avares://CouchDebrief{path}")));
        return Loaded[path] = reader.ReadToEnd();
    }

    /// <summary>MultiBinding: [file name, CoachId] → SVG markup for <c>Svg.Source</c>.</summary>
    public static readonly IMultiValueConverter Converter = new FuncMultiValueConverter<object?, string?>(values =>
        values.ToList() is [string file, CoachId coach] ? Load(coach, file) : null);

    /// <summary>The icon of the app's windows, with the coach on it.</summary>
    public static WindowIcon Icon(CoachId coach) => Icons.TryGetValue(coach, out var hit) ? hit : Icons[coach] = coach == CoachId.John
        ? new(AssetLoader.Open(new Uri("avares://CouchDebrief/Assets/couch-debrief.ico")))
        : new(new MemoryStream(TrayJohn.Ico(coach, [("john-icon-16.svg", 16), ("john-icon-32.svg", 32), ("john-icon-256.svg", 256)])));
}
