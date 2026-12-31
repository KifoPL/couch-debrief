using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App;

/// <summary>Rocket League's window on this PC. Windows lets a program hand over the front only while it is in front itself, for as long as it
/// stays there; there is no time limit after the click.</summary>
[SupportedOSPlatform("windows")]
sealed class GameWindow : IGameWindow
{
    static readonly string Game = RocketLeague.RocketLeague.Definition().ProcessName;

    public InFront Front
    {
        get
        {
            var window = GetForegroundWindow();
            _ = GetWindowThreadProcessId(window, out var id);
            if (id == Environment.ProcessId) return InFront.App;
            try
            {
                using var p = Process.GetProcessById((int)id);
                return p.ProcessName.Equals(Game, StringComparison.OrdinalIgnoreCase) && !IsIconic(window) ? InFront.Game : InFront.Other;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return InFront.Other; } // it closed just now
        }
    }

    public void Bring()
    {
        foreach (var p in Process.GetProcessesByName(Game))
            using (p)
                try
                {
                    if (p.MainWindowHandle is var window && window == 0) continue;
                    if (IsIconic(window)) ShowWindowAsync(window, SW_RESTORE); // does not wait for the game, which may be busy loading
                    SetForegroundWindow(window); // when Windows says no, it only flashes the taskbar button
                    return;
                }
                catch (InvalidOperationException) { } // it closed just now
    }

    const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll")]
    static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    static extern bool ShowWindowAsync(nint window, int command);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(nint window);
}
