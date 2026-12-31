using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The "Per match" card keeps every number and its change inside its own column, down to the smallest window.</summary>
[Collection(HeadlessUi.Name)]
public class PerMatchLayoutTests
{
    static readonly DateTime Now = new(2026, 12, 17, 20, 30, 0);

    /// <summary>Every attempt on target this month, none before: the widest value there is.</summary>
    static GameHistory AllIn()
    {
        var h = GameHistory.InMemory();
        for (var i = 0; i < 36; i++)
        {
            var at = i < 18 ? Now.AddDays(-i / 3 * 2).AddHours(-1 - i % 3 * 0.15) : Now.AddDays(-32 - (i - 18)).AddHours(-2);
            h.Add(DashboardFixture.Game(at, i % 2 == 0, missed: i < 18 ? 0 : 1, shots: i < 18 ? 2 : 0, mateMinutes: i == 5 ? 1.2 : 5), at.ToUniversalTime());
        }
        return h;
    }

    /// <summary>The row ends where the card under it ends, also in 1v1, where "Teammate left early" is hidden.</summary>
    [Theory, InlineData(1, 960), InlineData(1, 720), InlineData(2, 960), InlineData(2, 720)]
    public Task The_row_ends_at_the_same_right_edge_as_the_next_one(int teamSize, double width) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = new MainViewModel(new Settings()) { Clock = () => GoalFixture.Now, History = GoalFixture.Before(teamSize: teamSize) };
            vm.Refresh();
            vm.DashboardOpen = true;
            Assert.Equal(teamSize > 1, vm.HasMateLeft);
            var w = new MainWindow { DataContext = vm, Width = width, Height = 900 };
            w.Show();
            w.UpdateLayout();
            double Right(string label)
            {
                var card = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == label && t.Classes.Contains("label")).FindAncestorOfType<Border>()!;
                return card.TranslatePoint(new Point(card.Bounds.Width, 0), w)!.Value.X;
            }
            Assert.Equal(Right("Wins vs losses"), Right(teamSize > 1 ? "Teammate left early" : "Per match"), 0.5);
            w.Close();
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);

    [Theory]
    [InlineData(720, false, "↑ 17 pts")]
    [InlineData(720, true, "↑ 100 pts")]
    [InlineData(960, false, "↑ 17 pts")]
    [InlineData(960, true, "↑ 100 pts")]
    public Task Nothing_leaves_its_column(double width, bool widest, string change) => ScreenshotTests.Session.Dispatch(() =>
    {
        MainWindow.Motion = false;
        try
        {
            var vm = new MainViewModel(new Settings { PlayerId = "me", AiModel = "x", AiKeyProtected = "x" })
            { Clock = () => Now, History = widest ? AllIn() : DashboardFixture.HistoryWithPast(Now) };
            vm.Refresh();
            vm.DashboardOpen = true;
            var w = new MainWindow { DataContext = vm, Width = width, Height = 900 };
            w.Show();
            w.UpdateLayout();
            var list = w.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.ItemsSource is IEnumerable<PerMatchNumber>);
            var columns = list.ItemsPanelRoot!.Children;
            foreach (var column in columns)
                foreach (var t in column.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
                {
                    var right = t.TranslatePoint(new Point(t.TextLayout.WidthIncludingTrailingWhitespace, 0), column)!.Value.X;
                    Assert.True(right <= column.Bounds.Width, $"\"{t.Text}\" ends at {right:0.0} in a column of {column.Bounds.Width:0.0}");
                }
            Assert.Equal((widest ? "100%" : "60%", change), (vm.PerMatch[^1].Value, vm.PerMatch[^1].Change?.Text));
            Assert.Equal(columns.Select(c => c.Bounds.X).Order(), columns.Select(c => c.Bounds.X).Distinct()); // side by side, in order
            if (width >= 960) Assert.All(columns, c => Assert.Equal(columns[0].Bounds.Width, c.Bounds.Width, 1.0)); // equal while there is room
            ScreenshotTests.Keep(w, $"per-match-{(widest ? "widest" : "usual")}-{width}");
            w.Close();
        }
        finally { MainWindow.Motion = true; }
    }, CancellationToken.None);
}
