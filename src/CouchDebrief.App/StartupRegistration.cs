using System;
using Microsoft.Win32;

namespace CouchDebrief.App;

/// <summary>Start-with-Windows via the per-user Run key. Launched minimized so it goes straight to the tray.</summary>
public static class StartupRegistration
{
    public const string MinimizedArg = "--minimized";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "CouchDebrief";

#if DEBUG
    const bool DebugBuild = true;
#else
    const bool DebugBuild = false;
#endif

    public static void Apply(bool enabled)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null) return;
        switch (Change(enabled, key.GetValue(ValueName) as string, Environment.ProcessPath, DebugBuild))
        {
            case null: return;
            case "": key.DeleteValue(ValueName, throwOnMissingValue: false); return;
            case var command: key.SetValue(ValueName, command); return;
        }
    }

    /// <summary>
    /// What the Run value must become: null leaves it as it is, "" deletes it, anything else is the command to write.
    /// Only a change is written, and a Debug build (dev and test runs) never touches it, so it cannot repoint or drop the
    /// entry of the installed app.
    /// </summary>
    public static string? Change(bool enabled, string? current, string? exe, bool debugBuild)
    {
        if (debugBuild || exe is null) return null;
        if (!enabled) return current is null ? null : "";
        var command = $"\"{exe}\" {MinimizedArg}";
        return current == command ? null : command;
    }
}
