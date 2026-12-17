using System.Diagnostics;
using System.Text.Json;

namespace CouchDebrief.RocketLeague;

/// <summary>Runs the bundled rrrocket (MIT, github.com/nickbabcock/rrrocket) to turn a .replay into JSON with network frames.</summary>
public static class Rrrocket
{
    public static string ExePath => Path.Combine(AppContext.BaseDirectory, "tools",
        OperatingSystem.IsWindows() ? "rrrocket.exe" : "rrrocket");

    public static async Task<JsonDocument> ParseAsync(string replayPath, CancellationToken ct = default)
    {
        if (!File.Exists(ExePath)) throw new FileNotFoundException("rrrocket is missing next to the app", ExePath);
        var psi = new ProcessStartInfo(ExePath) { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        psi.ArgumentList.Add("-n");
        psi.ArgumentList.Add(replayPath);

        using var p = Process.Start(psi)!;
        var stderr = p.StandardError.ReadToEndAsync(ct);
        var doc = await JsonDocument.ParseAsync(p.StandardOutput.BaseStream, cancellationToken: ct);
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidOperationException($"rrrocket failed on {replayPath}: {await stderr}");
        return doc;
    }
}
