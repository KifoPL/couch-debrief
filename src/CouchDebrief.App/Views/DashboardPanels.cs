using Avalonia;
using Avalonia.Controls;

namespace CouchDebrief.App.Views;

/// <summary>
/// Your numbers: the heading, win rate, played, per match, teammate left early, wins vs losses and the way to a key.
/// As on one column: two rows of two cards, then the rest. Much room: the rest goes beside those rows. Little: only the two small cards share a row.
/// </summary>
public sealed class NumbersPanel : Panel
{
    const double Gap = 10, BesideFrom = 1330, Mate = 196;
    /// <summary>The narrowest two rows of two: under this "100% ↑ 100 pts" has no room.</summary>
    public const double PairsFrom = 650;

    protected override Size MeasureOverride(Size available) => new(available.Width, Lay(available.Width, (c, r) => { c.Measure(r.Size); return c.DesiredSize.Height; }, double.PositiveInfinity));

    protected override Size ArrangeOverride(Size final) { Lay(final.Width, (c, r) => { c.Arrange(r); return r.Height; }, 0); return final; }

    double Lay(double width, Func<Control, Rect, double> put, double free)
    {
        var (head, win, played, match, mate, compare, key) = (Children[0], Children[1], Children[2], Children[3], Children[4], Children[5], Children[6]);
        var y = 0.0;
        // Side by side, as high as the higher one. While the window goes from one layout to the other the panel can be handed no width at all for a pass.
        void Row(double x, params (Control Card, double Width)[] cards)
        {
            var shown = cards.Where(c => c.Card.IsVisible).ToArray();
            if (shown.Length == 0) return;
            var high = free == 0 ? shown.Max(c => c.Card.DesiredSize.Height) : free;
            var tall = 0.0;
            foreach (var (c, w) in shown) { tall = Math.Max(tall, put(c, new(x, y, Math.Max(0, w), high))); x += w + Gap; }
            y += tall + Gap;
        }
        Row(0, (head, width));
        if (width < PairsFrom)
        {
            Row(0, (win, width));
            Row(0, (played, mate.IsVisible ? width - Mate - Gap : width), (mate, Mate));
            Row(0, (match, width));
            Row(0, (compare, width));
            Row(0, (key, width));
            return y - Gap;
        }
        var beside = width >= BesideFrom;
        var w = beside ? Math.Floor((width - Gap) / 2) : width;
        var top = y;
        var first = Math.Round((w - Gap) * 0.6);
        Row(0, (win, first), (played, w - Gap - first));
        Row(0, (match, mate.IsVisible ? w - Mate - Gap : w), (mate, Mate));
        if (!beside) { Row(0, (compare, width)); Row(0, (key, width)); return y - Gap; }
        var left = y;
        y = top;
        Row(w + Gap, (key, w));
        // Down to the line the left side ends on.
        if (free == 0) { var high = Math.Max(compare.DesiredSize.Height, left - Gap - y); put(compare, new(w + Gap, y, w, high)); y += high + Gap; }
        else Row(w + Gap, (compare, w));
        return Math.Max(left, y) - Gap;
    }
}

/// <summary>The games of a session: one under the other, or in rows of two or three where a card keeps a readable width. Newest first, row by row.</summary>
public sealed class CardGrid : Panel
{
    const double Gap = 8, Narrowest = 480;

    protected override Size MeasureOverride(Size available) => new(available.Width, Lay(available.Width, (c, r) => c.Measure(r.Size.WithHeight(double.PositiveInfinity))));

    protected override Size ArrangeOverride(Size final) { Lay(final.Width, (c, r) => c.Arrange(r)); return final; }

    double Lay(double width, Action<Control, Rect> put)
    {
        var across = (int)Math.Clamp((width + Gap) / (Narrowest + Gap), 1, 3);
        var w = Math.Floor((width - Gap * (across - 1)) / across);
        var y = 0.0;
        foreach (var row in Children.Chunk(across))
        {
            for (var i = 0; i < row.Length; i++) put(row[i], new(i * (w + Gap), y, w, row[i].DesiredSize.Height));
            var height = row.Max(c => c.DesiredSize.Height);
            // A line more or less does not show; next to an opened list a card keeps its own height.
            for (var i = 0; i < row.Length; i++)
                if (height - row[i].DesiredSize.Height is > 0 and < 30) put(row[i], new(i * (w + Gap), y, w, height));
            y += height + Gap;
        }
        return Math.Max(0, y - Gap);
    }
}
