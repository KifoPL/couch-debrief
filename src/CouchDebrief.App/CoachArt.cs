using Avalonia.Data.Converters;
using Avalonia.Platform;
using CouchDebrief.Core;

namespace CouchDebrief.App;

/// <summary>
/// Each coach's own copy of John's art: <c>Assets/john/&lt;she|they&gt;/</c> with John's file names. A file a coach does not
/// have falls back to John's, so a missing drawing never leaves a hole.
/// </summary>
public static class CoachArt
{
    static string? Folder(CoachVariant v) => v switch { CoachVariant.She => "she", CoachVariant.They => "they", _ => null };

    /// <summary>The asset path of a file for this coach, e.g. (She, "john-tone-gentle.svg") → /Assets/john/she/john-tone-gentle.svg.</summary>
    public static string Path(CoachVariant v, string file) =>
        Folder(v) is { } f && AssetLoader.Exists(new Uri($"avares://CouchDebrief/Assets/john/{f}/{file}"))
            ? $"/Assets/john/{f}/{file}"
            : $"/Assets/john/{file}";

    /// <summary>
    /// MultiBinding: [file name, CoachVariant, optional CoachTone] → SVG markup for <c>Svg.Source</c>, in the tone's colours
    /// when a tone is given and as drawn without one (the tone portraits).
    /// </summary>
    public static readonly IMultiValueConverter Converter = new FuncMultiValueConverter<object?, string?>(values => values.ToList() switch
    {
        [string file, CoachVariant v, CoachTone tone] => JohnTint.Load(Path(v, file), tone),
        [string file, CoachVariant v] => JohnTint.Load(Path(v, file), CoachTone.Honest),
        _ => null,
    });
}
