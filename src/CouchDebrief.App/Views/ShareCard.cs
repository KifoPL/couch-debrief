using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using SkiaSharp;

namespace CouchDebrief.App.Views;

/// <summary>
/// A take as a 1200×630 picture: the coach on the couch, the take in their bubble, the game in one line and the site. Sized for
/// link previews and chat apps. Only the scoreboard goes on it, never a player name.
/// </summary>
public static class ShareCard
{
    public const int Width = 1200, Height = 630;

    public static RenderTargetBitmap Render(SharedTake take, CoachVariant variant, CoachTone tone, string coachName)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(Width, Height));
        bitmap.Render(Build(take, variant, tone, coachName));
        return bitmap;
    }

    /// <summary>The picture as controls, laid out.</summary>
    internal static Grid Build(SharedTake take, CoachVariant variant, CoachTone tone, string coachName)
    {
        var app = Application.Current!;
        IBrush Brush(string key) => (IBrush)app.FindResource(key)!;

        var card = new Grid
        {
            Width = Width, Height = Height, Background = Brush("RoomBrush"),
            ColumnDefinitions = new("380,*"), RowDefinitions = new("*,Auto"),
            [TextElement.FontFamilyProperty] = JohnText.Inter, // outside a window the theme gives no font
        };
        var john = new Image { Source = Coach(variant, tone), Width = 340, Height = 255, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(32, 0, 0, 0) };
        card.Children.Add(john);

        var bubble = new Border
        {
            Background = Brush("CushionBrush"), CornerRadius = new CornerRadius(28), Padding = new Thickness(40, 32),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Spacing = 18,
                Children =
                {
                    new TextBlock
                    {
                        [JohnText.TextProperty] = take.Take, FontSize = take.Take.Length > 160 ? 32 : 40,
                        LineHeight = take.Take.Length > 160 ? 42 : 50, TextWrapping = TextWrapping.Wrap, Foreground = Brush("PaperBrush"),
                        MaxLines = 6, TextTrimming = TextTrimming.WordEllipsis,
                    },
                    new TextBlock { Text = take.Game, FontSize = 24, TextWrapping = TextWrapping.Wrap, Foreground = Brush("MutedTextBrush") },
                },
            },
        };
        // The tail points back at the coach, as in the app.
        var tail = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M28,0 L0,22 L28,44 Z"), Fill = Brush("CushionBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, -1, 0),
        };
        var said = new Grid { ColumnDefinitions = new("Auto,*"), Margin = new Thickness(0, 24, 64, 0), VerticalAlignment = VerticalAlignment.Center };
        said.Children.Add(tail);
        Grid.SetColumn(bubble, 1);
        said.Children.Add(bubble);
        Grid.SetColumn(said, 1);
        card.Children.Add(said);

        var foot = new Grid
        {
            ColumnDefinitions = new("*,Auto"), Margin = new Thickness(48, 0, 64, 36),
            Children =
            {
                new TextBlock { [JohnText.TextProperty] = coachName, FontSize = 26, Foreground = Brush("PaperBrush") },
            },
        };
        var site = new TextBlock { Text = "couchdebrief.com", FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = Brush("ShellBrush") };
        Grid.SetColumn(site, 1);
        foot.Children.Add(site);
        Grid.SetRow(foot, 1);
        Grid.SetColumnSpan(foot, 2);
        card.Children.Add(foot);

        var size = new Size(Width, Height);
        card.Measure(size);
        card.Arrange(new Rect(size));
        return card;
    }

    /// <summary>The coach on the couch in the tone's colours, drawn by Skia at twice the size it shows.</summary>
    static Bitmap Coach(CoachVariant variant, CoachTone tone)
    {
        using var svg = new Svg.Skia.SKSvg();
        svg.FromSvg(JohnTint.Load(CoachArt.Path(variant, "john-couch.svg"), tone));
        var pic = svg.Picture!;
        const int w = 600, h = 450;
        var scale = Math.Min(w / pic.CullRect.Width, h / pic.CullRect.Height);
        using var bmp = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(scale);
            canvas.DrawPicture(pic);
        }
        using var img = SKImage.FromBitmap(bmp);
        using var png = img.Encode(SKEncodedImageFormat.Png, 100);
        return new Bitmap(png.AsStream());
    }
}
