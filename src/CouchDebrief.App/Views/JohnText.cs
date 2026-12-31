using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.Views;

/// <summary>
/// The coach's words in his own font. The bundled Fredoka has no ready-made ą or ś, but it has the letters and the marks and can put
/// them together, so the text is taken apart for drawing only. A text with a letter Fredoka can't draw (Cyrillic, Romanian ș) is
/// set in Inter as a whole, so two fonts never meet in one line.
/// </summary>
public static class JohnText
{
    public static readonly AttachedProperty<string?> TextProperty = AvaloniaProperty.RegisterAttached<TextBlock, string?>("Text", typeof(JohnText));

    public static string? GetText(TextBlock t) => t.GetValue(TextProperty);
    public static void SetText(TextBlock t, string? value) => t.SetValue(TextProperty, value);

    /// <summary>What a screen reader gets while the words are still coming; null for the words themselves.</summary>
    public static readonly AttachedProperty<string?> SpokenProperty = AvaloniaProperty.RegisterAttached<TextBlock, string?>("Spoken", typeof(JohnText));

    public static string? GetSpoken(TextBlock t) => t.GetValue(SpokenProperty);
    public static void SetSpoken(TextBlock t, string? value) => t.SetValue(SpokenProperty, value);

    static JohnText()
    {
        TextProperty.Changed.AddClassHandler<TextBlock>((t, e) => Show(t, e.GetNewValue<string?>() ?? ""));
        SpokenProperty.Changed.AddClassHandler<TextBlock>((t, _) => Name(t));
    }

    static void Name(TextBlock t) => AutomationProperties.SetName(t, GetSpoken(t) ?? CoachPrompt.Whole(GetText(t) ?? "")); // whole letters

    /// <summary>The app's text font by name, for what is drawn outside a window and so gets no font from the theme.</summary>
    internal static readonly FontFamily Inter = new("fonts:Inter#Inter");

    static void Show(TextBlock t, string text)
    {
        text = CoachPrompt.Whole(text); // half an emoji (a name cut at a length) would throw
        var font = (FontFamily)Application.Current!.FindResource("DisplayFont")!;
        var apart = text.Normalize(NormalizationForm.FormD);
        var his = Draws(font, apart);
        t.FontFamily = his ? font : Inter;
        t.FontWeight = his ? FontWeight.SemiBold : FontWeight.Medium;
        t.ClipToBounds = false; // the dot on a capital Ż reaches just over the first line
        t.Text = his ? apart : text;
        Name(t);
    }

    static bool Draws(FontFamily font, string text)
    {
        var glyphs = new Typeface(font, FontStyle.Normal, FontWeight.SemiBold).GlyphTypeface.CharacterToGlyphMap;
        return text.EnumerateRunes().All(r => Rune.IsControl(r) || glyphs.ContainsGlyph(r.Value));
    }
}
