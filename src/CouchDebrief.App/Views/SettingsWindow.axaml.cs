using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        // The width the content really gets: big text (Accessibility.ScaleText) leaves less of it than the window has.
        Sections.SizeChanged += (_, e) =>
        {
            Sections.Classes.Set("narrow", e.NewSize.Width < 640);
            Mechanic.IsVisible = e.NewSize.Width >= 640; // the narrow layout hides only its place, and a coach nobody sees must not move
            Sections.Classes.Set("small", e.NewSize.Width < 760);
        };
        CoachGrid.KeyDown += (_, e) => MovePick(CoachGrid, e, 3);
        PronounPills.KeyDown += (_, e) => MovePick(PronounPills, e, 1);
    }

    /// <summary>The arrow keys move the pick within a radio group laid out in rows; a tile's button is alone in its container, so the theme can't.</summary>
    static void MovePick(Control group, KeyEventArgs e, int columns)
    {
        var step = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -columns, Key.Down => columns, _ => 0 };
        if (step == 0 || e.Source is not RadioButton from) return;
        e.Handled = true; // never scrolls the page away under the pick
        var all = group.GetVisualDescendants().OfType<RadioButton>().ToList();
        if (all.ElementAtOrDefault(all.IndexOf(from) + step) is not { } to) return;
        to.IsChecked = true;
        to.Focus(NavigationMethod.Directional);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        // The device code goes to the real clipboard.
        if (DataContext is not SettingsViewModel vm) return;
        vm.SaveBlocked += FocusProblem;
        Icon = CoachArt.Icon(vm.Coach);
        vm.CopyText = text => _ = Clipboard?.SetTextAsync(text);
        vm.PickFolder = async () =>
        {
            var start = Directory.Exists(vm.ReplayFolder) ? await StorageProvider.TryGetFolderFromPathAsync(vm.ReplayFolder) : null;
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Replay folder", SuggestedStartLocation = start });
            return picked is [var folder, ..] ? folder.TryGetLocalPath() : null;
        };
    }

    /// <summary>Opens a section: Settings opened for a reason. "Set up the coach" lands on the AI choice itself, anything else on the row in the list.</summary>
    public void Show(SettingsSection section)
    {
        if (DataContext is SettingsViewModel vm) vm.Section = section;
        FocusLater(() => section == SettingsSection.Ai ? First() : Sections.ContainerFromIndex((int)section));
    }

    /// <summary>Save was refused: the focus goes to what puts it right. The section with it is open already.</summary>
    void FocusProblem()
    {
        if (DataContext is not SettingsViewModel vm) return;
        FocusLater(() => vm.Section switch
        {
            SettingsSection.Ai when vm.ShowKeyFields => vm.HasKeyWarning || !vm.IsCustomProvider ? KeyBox : EndpointBox,
            SettingsSection.Ai => PlanButton() ?? First(),
            SettingsSection.RocketLeague => vm.ReminderChanged ? ReminderSwitch : ShowMeSwitch,
            _ => null,
        });
    }

    /// <summary>After the section is on screen: before that nothing in it can take the focus.</summary>
    static void FocusLater(Func<Control?> what) => Dispatcher.UIThread.Post(() => what()?.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);

    /// <summary>Where the open section starts: its picked choice, else the first control.</summary>
    Control? First()
    {
        var all = OnPage<Control>().Where(c => c is Button or TextBox && c.Focusable && c.IsTabStop).ToList();
        return all.FirstOrDefault(c => c is RadioButton { IsChecked: true }) ?? all.FirstOrDefault();
    }

    /// <summary>The picked plan's next step: sign in, turn it on, download. Never the way to stop one that is running.</summary>
    Control? PlanButton() => OnPage<Button>().FirstOrDefault(b => b is not ToggleButton && b.Content is not "Cancel");

    IEnumerable<T> OnPage<T>() where T : Control =>
        (Sections.SelectedContent as Control)?.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c.TemplatedParent is null) ?? [];

    /// <summary>Closing the window mid sign-in stops it: no polling GitHub for a window that is gone. A Copilot download goes on.</summary>
    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        (DataContext as SettingsViewModel)?.Closed();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Esc closes the list without a change (unsure keeps it open: it is the question).
        if (e.Key == Key.Escape && DataContext is SettingsViewModel { PickerOpen: true } vm) { vm.ClosePickerCommand.Execute(null); e.Handled = true; }
        // Enter on the list goes into the section. It must not save and close the window, as it does in a field.
        if (e.Key == Key.Enter && e.Source is TabItem) { First()?.Focus(NavigationMethod.Tab); e.Handled = true; }
        // Ctrl+Tab and Ctrl+Shift+Tab: the next and the previous section, from anywhere.
        if (e.Key == Key.Tab && e.KeyModifiers.HasFlag(KeyModifiers.Control) && DataContext is SettingsViewModel all)
        {
            var n = Enum.GetValues<SettingsSection>().Length;
            all.Section = (SettingsSection)(((int)all.Section + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? n - 1 : 1)) % n);
            FocusLater(() => Sections.ContainerFromIndex(all.SectionIndex));
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
