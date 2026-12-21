using Avalonia.Controls;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>Windows' text size reaches the app, and the coach and his take have names a screen reader can say.</summary>
public sealed class AccessibilityTests
{
    [Fact]
    public Task Bigger_text_in_Windows_scales_the_window() => ScreenshotTests.Session.Dispatch(() =>
    {
        var w = new MainWindow { DataContext = new MainViewModel(new Settings()) };
        var width = w.Width;
        CouchDebrief.App.Accessibility.ScaleText(w, 1.5);
        var scaled = Assert.IsType<LayoutTransformControl>(w.Content);
        Assert.Equal(1.5, ((Avalonia.Media.ScaleTransform)scaled.LayoutTransform!).ScaleX);
        Assert.Equal(width * 1.5, w.Width);
    }, CancellationToken.None);

    [Fact]
    public Task Normal_text_leaves_the_window_alone() => ScreenshotTests.Session.Dispatch(() =>
    {
        var w = new MainWindow { DataContext = new MainViewModel(new Settings()) };
        var content = w.Content;
        CouchDebrief.App.Accessibility.ScaleText(w, 1);
        Assert.Same(content, w.Content);
    }, CancellationToken.None);

    [Fact]
    public Task The_coach_has_a_name_for_screen_readers() => ScreenshotTests.Session.Dispatch(() =>
    {
        var w = new MainWindow { DataContext = new MainViewModel(new Settings()) };
        w.Show();
        var john = ScreenshotTests.HeaderJohn(w);
        Assert.Equal("John Debrief", Avalonia.Automation.AutomationProperties.GetName(john));
        w.Close();
    }, CancellationToken.None);
}
