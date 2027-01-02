using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text.Json;

namespace CouchDebrief.RocketLeague;

/// <summary>Runs the bundled rrrocket (MIT, github.com/nickbabcock/rrrocket) to turn a .replay into JSON with network frames.</summary>
public static class Rrrocket
{
    static readonly string Name = OperatingSystem.IsWindows() ? "rrrocket.exe" : "rrrocket";
    static string Bundled => Path.Combine(AppContext.BaseDirectory, "tools", Name);

    /// <summary>The bundled binary, or one on PATH (the build only downloads the Windows one).</summary>
    public static string ExePath => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Where(d => d != "").Select(d => Path.Combine(d, Name)).Prepend(Bundled).FirstOrDefault(File.Exists) ?? Bundled;

    public static bool IsAvailable => File.Exists(ExePath);

    /// <summary>A replay takes rrrocket a second or two; one still running after this is stuck and is stopped.</summary>
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    /// <summary>Hands the replay's JSON to <paramref name="read"/>. It is gone afterwards: clone any element that has to outlive the call.</summary>
    /// <param name="network">Include the per-frame network data (slow); false reads the header only.</param>
    /// <exception cref="InvalidOperationException">rrrocket failed; the message carries what it wrote to stderr.</exception>
    /// <exception cref="TimeoutException">rrrocket ran past the limit and was stopped.</exception>
    public static async Task<T> ReadAsync<T>(string replayPath, Func<JsonElement, T> read, bool network = true, CancellationToken ct = default)
    {
        var exe = ExePath;
        if (!File.Exists(exe)) throw new FileNotFoundException("rrrocket is missing next to the app", exe);
        using var output = await RunAsync(exe, network ? ["-n", replayPath] : [replayPath], Limit, ct);
        return await Task.Run(() => Use(output, read), ct);
    }

    /// <summary>
    /// A replay is about 18 MB of JSON, and its parser leaves buffers of that size in a shared pool, kept for each thread that ever read one:
    /// the app grew to 1-2 GB. So each read gets a thread of its own, whose buffers go with it, and the memory goes back to Windows at once.
    /// </summary>
    internal static T Use<T>(MemoryStream json, Func<JsonElement, T> read)
    {
        T result = default!;
        ExceptionDispatchInfo? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var doc = JsonDocument.Parse(json.GetBuffer().AsMemory(0, (int)json.Length));
                result = read(doc.RootElement);
            }
            catch (Exception e) { failed = ExceptionDispatchInfo.Capture(e); }
        }) { IsBackground = true, Name = "Replay reader" };
        thread.Start();
        thread.Join();
        json.Dispose();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        failed?.Throw();
        return result;
    }

    /// <summary>
    /// Runs <paramref name="exe"/> and returns its stdout once it exited with 0. On cancel or past <paramref name="limit"/> the
    /// process and anything it started are killed, so no parser keeps a core busy after the app stopped waiting.
    /// </summary>
    internal static async Task<MemoryStream> RunAsync(string exe, IEnumerable<string> args, TimeSpan limit, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = Process.Start(psi)!;
        // Parsing a replay takes a core for a moment, often while the next match loads: the game goes first.
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException) { }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(limit);
        var output = new MemoryStream();
        try
        {
            var stderr = p.StandardError.ReadToEndAsync(timeout.Token);
            await p.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token);
            await p.WaitForExitAsync(timeout.Token);
            // Checked before parsing: a failed run's stdout is empty, and its reason is on stderr.
            if (p.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(exe)} exited with {p.ExitCode}: {(await stderr).Trim()}");
            output.Position = 0;
            return output;
        }
        catch (Exception e)
        {
            output.Dispose();
            if (e is not OperationCanceledException) throw;
            try { p.Kill(entireProcessTree: true); }
            catch (Exception k) when (k is InvalidOperationException or System.ComponentModel.Win32Exception) { } // already gone
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException($"{Path.GetFileName(exe)} ran past {limit.TotalSeconds:0} s and was stopped");
        }
    }
}
