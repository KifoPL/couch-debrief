using System.Threading;

namespace CouchDebrief.App;

/// <summary>
/// One Couch Debrief per Windows session. Two copies both write history.json, and an older copy saved its stale
/// numbers over the newer one's (issue 50). Starting it again brings the open window to the front instead.
/// </summary>
static class SingleInstance
{
    const string MutexName = @"Local\CouchDebrief", ShowName = @"Local\CouchDebrief.Show";
    static Mutex? _mutex;          // held for the life of the process
    static EventWaitHandle? _show; // set by a later start

    /// <summary>True for the first copy. A later copy asks the first to show its window and gets false: it should exit.</summary>
    public static bool Claim()
    {
        if (!OperatingSystem.IsWindows()) return true;
        _mutex = new Mutex(true, MutexName, out var first);
        if (first)
        {
            _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
            return true;
        }
        try { using var show = EventWaitHandle.OpenExisting(ShowName); show.Set(); }
        catch (WaitHandleCannotBeOpenedException) { } // the first copy is still starting up
        return false;
    }

    /// <summary>Runs <paramref name="show"/> (on a background thread) each time another copy is started.</summary>
    public static void OnStartedAgain(Action show, CancellationToken ct)
    {
        if (_show is not { } e) return;
        new Thread(() => { while (WaitHandle.WaitAny([e, ct.WaitHandle]) == 0) show(); }) { IsBackground = true }.Start();
    }
}
