using System.Diagnostics;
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

    /// <param name="network">Include the per-frame network data (slow); false reads the header only.</param>
    public static async Task<JsonDocument> ParseAsync(string replayPath, bool network = true, CancellationToken ct = default)
    {
        var exe = ExePath;
        if (!File.Exists(exe)) throw new FileNotFoundException("rrrocket is missing next to the app", exe);
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        if (network) psi.ArgumentList.Add("-n");
        psi.ArgumentList.Add(replayPath);

        using var p = Process.Start(psi)!;
        // Parsing a replay takes a core for a moment, often while the next match loads: the game goes first.
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException) { }
        var stderr = p.StandardError.ReadToEndAsync(ct);
        var doc = await JsonDocument.ParseAsync(p.StandardOutput.BaseStream, cancellationToken: ct);
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidOperationException($"rrrocket failed on {replayPath}: {await stderr}");
        return doc;
    }
}
