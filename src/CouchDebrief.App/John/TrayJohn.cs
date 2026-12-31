using Avalonia.Controls;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using SkiaSharp;

namespace CouchDebrief.App.John;

/// <summary>
/// The tray icon follows John's face: the artist's hand-pixelled 16 and 32 px icon of <see cref="MainViewModel.HeroPose"/>,
/// in the saved coach's set (<see cref="CoachArt"/>), swapped on changes, never animated. The tooltip is <see cref="MainViewModel.HeroNote"/>.
/// </summary>
public sealed class TrayJohn
{
    readonly TrayIcon _icon;
    readonly MainViewModel _vm;
    static readonly Dictionary<(CoachId, string), WindowIcon> Icons = [];

    /// <summary>The pose on the tray now.</summary>
    public string? Pose { get; private set; }
    CoachId _coach;

    public TrayJohn(TrayIcon icon, MainViewModel vm)
    {
        _icon = icon;
        _vm = vm;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.HeroPose) or nameof(MainViewModel.HeroNote) or nameof(MainViewModel.Settings)) Update();
        };
        Update();
    }

    void Update()
    {
        _icon.ToolTipText = $"Couch Debrief\n{_vm.HeroNote}";
        var coach = _vm.Settings.Coach;
        if (_vm.HeroPose == Pose && coach == _coach) return;
        (Pose, _coach) = (_vm.HeroPose, coach);
        _icon.Icon = Icon(Pose, coach);
    }

    /// <summary>The pose's 16 and 32 px drawings, so Windows picks the hand-pixelled one for its DPI.</summary>
    public static WindowIcon Icon(string pose, CoachId coach = CoachId.John) =>
        Icons.TryGetValue((coach, pose), out var hit) ? hit : Icons[(coach, pose)] = new WindowIcon(new MemoryStream(Ico(pose, coach)));

    public static byte[] Ico(string pose, CoachId coach = CoachId.John) =>
        Ico(coach, [($"tray/john-tray-{pose}-16.svg", 16), ($"tray/john-tray-{pose}-32.svg", 32)]);

    /// <summary>One .ico with each file at its size.</summary>
    internal static byte[] Ico(CoachId coach, (string File, int Px)[] sizes)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        var pngs = sizes.Select(s => Png(coach, s.File, s.Px)).ToList();
        var offset = 6 + 16 * pngs.Count;
        foreach (var (png, (_, px)) in pngs.Zip(sizes))
        {
            w.Write((byte)px); w.Write((byte)px); w.Write((byte)0); w.Write((byte)0); // 256 is written as 0
            w.Write((short)1); w.Write((short)32); w.Write(png.Length); w.Write(offset);
            offset += png.Length;
        }
        foreach (var png in pngs) w.Write(png);
        return ms.ToArray();
    }

    /// <summary>The drawing at the asked size; the tray's own files are drawn one SVG pixel to one screen pixel.</summary>
    static byte[] Png(CoachId coach, string file, int px)
    {
        using var svg = new Svg.Skia.SKSvg();
        svg.FromSvg(CoachArt.Load(coach, file));
        using var bmp = new SKBitmap(px, px, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.Transparent);
            if (svg.Picture is { } pic)
            {
                canvas.Scale(px / pic.CullRect.Width);
                canvas.DrawPicture(pic);
            }
        }
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }
}
