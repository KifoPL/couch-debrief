using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App.Views;

public partial class MainWindow : Window
{
    /// <summary>
    /// Off when Windows animations are off, and in headless screenshots so a frame never catches a take mid-fade. Off, John
    /// holds the static pose of his state and nothing loops.
    /// </summary>
    public static bool Motion { get; set; } = true;

    public MainWindow()
    {
        InitializeComponent();
        if (Motion) Scroll.Classes.Add("motion");
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not MainViewModel vm) return;
        vm.CopyText = text => Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
        vm.SaveTakeImage = async take =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the take as a picture",
                SuggestedFileName = $"couch-debrief-take-{DateTime.Now:yyyy-MM-dd-HHmm}.png",
                DefaultExtension = "png",
                FileTypeChoices = [FilePickerFileTypes.ImagePng],
            });
            if (file is null) return;
            using var card = ShareCard.Render(take, vm.Settings.CoachVariant, vm.Settings.CoachTone, vm.CoachName);
            await using var stream = await file.OpenWriteAsync();
            card.Save(stream, new PngBitmapEncoderOptions());
        };
    }

    /// <summary>The window was closed by the player and went to the tray.</summary>
    public event Action? HiddenToTray;

    // Closing hides to the tray; Quit lives in the tray menu.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!e.IsProgrammatic) { e.Cancel = true; Hide(); HiddenToTray?.Invoke(); }
        base.OnClosing(e);
    }
}
