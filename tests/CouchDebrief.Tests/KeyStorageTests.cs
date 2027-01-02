using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.App.Views;
using CouchDebrief.Core;

namespace CouchDebrief.Tests;

/// <summary>The AI key on disk: DPAPI for the current Windows user, never the plain text, and readable again after a restart.</summary>
public class KeyStorageTests
{
    const string FakeKey = "sk-test-not-real";

    [Fact]
    public void A_saved_key_is_encrypted_on_disk_and_reads_back_after_a_restart()
    {
        if (!OperatingSystem.IsWindows()) return; // DPAPI is Windows-only, like the app's key storage
        var path = Path.Combine(Path.GetTempPath(), $"couch-debrief-{Guid.NewGuid():N}", "settings.json");
        try
        {
            new Settings { AiKeyProtected = ApiKeyProtector.Protect($"  {FakeKey} ") }.Save(path);

            Assert.DoesNotContain(FakeKey, File.ReadAllText(path));
            var stored = Settings.Load(path).AiKeyProtected; // a fresh load, as after a restart
            Assert.StartsWith("01000000D08C9DDF0115D1118C7A00C04FC297EB", Convert.ToHexString(Convert.FromBase64String(stored!))); // a DPAPI blob
            Assert.Equal(FakeKey, ApiKeyProtector.Unprotect(stored));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Fact]
    public void A_key_that_cannot_be_decrypted_reads_as_no_key()
    {
        Assert.Null(ApiKeyProtector.Unprotect(Convert.ToBase64String(new byte[64]))); // another user's or machine's blob
        Assert.Null(ApiKeyProtector.Protect("   "));
        Assert.Null(ApiKeyProtector.Unprotect("not base64!")); // a hand-edited settings.json: no key, not a crash
    }

    /// <summary>
    /// Every field and switch in Settings has a name for screen readers and UI Automation. The coach name, replay folder
    /// and start-with-Windows switch had none (found driving the real app through UI Automation).
    /// </summary>
    [Fact]
    public Task Every_settings_field_and_switch_has_an_accessible_name() => ScreenshotTests.Session.Dispatch(() =>
    {
        var (fields, unnamed) = (0, new List<string>());
        foreach (var section in Enum.GetValues<SettingsSection>())
        {
            var vm = new SettingsViewModel(new Settings { SaveReminder = true, ShowMe = true }) { Section = section, IsCustom = true };
            var w = ScreenshotTests.Open(() => new SettingsWindow { DataContext = vm }, 600, 720, true, $"settings names {section}");
            var here = w.GetVisualDescendants().Where(c => c is TextBox or ToggleSwitch or Slider).ToList();
            fields += here.Count;
            unnamed.AddRange(here.Where(c => string.IsNullOrWhiteSpace(AutomationProperties.GetName(c))).Select(c => $"{section}: {c.GetType().Name}"));
            w.Close();
        }
        Assert.Empty(unnamed);
        Assert.Equal(11, fields); // folder; reminder, sound, volume, Show me; name; endpoint, key, model; side by side; start with Windows
    }, CancellationToken.None);
}
