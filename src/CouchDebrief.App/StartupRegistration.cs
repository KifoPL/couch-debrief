using System;
using Microsoft.Win32;

namespace CouchDebrief.App;

/// <summary>Start-with-Windows via the per-user Run key. Launched minimized so it goes straight to the tray.</summary>
public static class StartupRegistration
{
    public const string MinimizedArg = "--minimized";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "CouchDebrief";

    /// <param name="installed">Velopack's install (Setup.exe or the portable zip); any other copy leaves the entry alone.</param>
    public static void Apply(bool enabled, bool installed)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null) return;
        switch (Change(enabled, key.GetValue(ValueName) as string, Environment.ProcessPath, installed))
        {
            case null: return;
            case "": key.DeleteValue(ValueName, throwOnMissingValue: false); return;
            case var command: key.SetValue(ValueName, command); return;
        }
    }

    /// <summary>
    /// What the Run value must become: null leaves it as it is, "" deletes it, anything else is the command to write.
    /// Only a change is written, and only by an installed copy: a run from source or a loose published build (a test
    /// build in a temp folder) cannot repoint the installed app's entry at a path that may be gone after the next cleanup.
    /// </summary>
    public static string? Change(bool enabled, string? current, string? exe, bool installed)
    {
        if (!installed || exe is null) return null;
        if (!enabled) return current is null ? null : "";
        var command = $"\"{exe}\" {MinimizedArg}";
        return current == command ? null : command;
    }
}
