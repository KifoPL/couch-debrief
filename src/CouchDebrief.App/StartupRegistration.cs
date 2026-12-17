using System;
using Microsoft.Win32;

namespace CouchDebrief.App;

/// <summary>Start-with-Windows via the per-user Run key. Launched minimized so it goes straight to the tray.</summary>
static class StartupRegistration
{
    public const string MinimizedArg = "--minimized";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "CouchDebrief";

    public static void Apply(bool enabled)
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } exe) return;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null) return;
        if (enabled) key.SetValue(ValueName, $"\"{exe}\" {MinimizedArg}");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
