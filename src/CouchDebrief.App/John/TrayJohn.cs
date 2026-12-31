using Avalonia.Controls;
using Avalonia.Platform;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using SkiaSharp;

namespace CouchDebrief.App.John;

/// <summary>
/// The tray icon follows John's face: the artist's hand-pixelled 16 and 32 px icon of <see cref="MainViewModel.HeroPose"/>,
/// in the saved coach's set (<see cref="CoachArt"/>), swapped on changes, never animated, never tinted. The tooltip is <see cref="MainViewModel.HeroNote"/>.
/// </summary>
public sealed class TrayJohn
{
    readonly TrayIcon _icon;
    readonly MainViewModel _vm;
    static readonly Dictionary<(CoachVariant, string), WindowIcon> Icons = [];

    /// <summary>The pose on the tray now.</summary>
    public string? Pose { get; private set; }
    CoachVariant _variant;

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
        var variant = _vm.Settings.CoachVariant;
        if (_vm.HeroPose == Pose && variant == _variant) return;
        Pose = _vm.HeroPose;
        _variant = variant;
        _icon.Icon = Icon(Pose, variant);
    }

    /// <summary>One .ico with the pose's 16 and 32 px drawings, so Windows picks the hand-pixelled one for its DPI.</summary>
    public static WindowIcon Icon(string pose, CoachVariant variant = CoachVariant.He) =>
        Icons.TryGetValue((variant, pose), out var hit) ? hit : Icons[(variant, pose)] = new WindowIcon(new MemoryStream(Ico(pose, variant)));

    public static byte[] Ico(string pose, CoachVariant variant = CoachVariant.He)
    {
        byte[][] pngs = [Png(pose, 16, variant), Png(pose, 32, variant)];
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write((short)0); w.Write((short)1); w.Write((short)pngs.Length);
        var offset = 6 + 16 * pngs.Length;
        foreach (var (png, px) in pngs.Zip((int[])[16, 32]))
        {
            w.Write((byte)px); w.Write((byte)px); w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32); w.Write(png.Length); w.Write(offset);
            offset += png.Length;
        }
        foreach (var png in pngs) w.Write(png);
        return ms.ToArray();
    }

    /// <summary>The icon drawn at exactly its own size: one SVG pixel is one screen pixel.</summary>
    static byte[] Png(string pose, int px, CoachVariant variant)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://CouchDebrief{CoachArt.Path(variant, $"tray/john-tray-{pose}-{px}.svg")}"));
        using var svg = new Svg.Skia.SKSvg();
        svg.Load(stream);
        using var bmp = new SKBitmap(px, px, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.Transparent);
            if (svg.Picture is { } pic) canvas.DrawPicture(pic);
        }
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }
}
