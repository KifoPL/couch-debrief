using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace CouchDebrief.App;

/// <summary>
/// Velopack against GitHub Releases. Only an installed copy (Setup.exe or the portable zip) can update; a run from source
/// or an old zip is not installed and never checks. Every failure surfaces as an exception for the view model to swallow.
/// </summary>
sealed class Updater
{
    const string RepoUrl = "https://github.com/KifoPL/couch-debrief";

    // Dev builds (0.1.1-dev.20261218.45) also read pre-releases, where the rolling dev build lives; stable builds never do.
    readonly UpdateManager _manager = new(new GithubSource(RepoUrl, accessToken: null, prerelease: BuildVersion.Contains('-')));
    UpdateInfo? _found;

    public bool IsInstalled => _manager.IsInstalled;

    /// <summary>Velopack's version when installed, else the one the build stamped (0.1.0-dev from source).</summary>
    public string Version => IsInstalled && _manager.CurrentVersion is { } v ? v.ToString() : BuildVersion;

    static string BuildVersion =>
        typeof(Updater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>The newer version's number, or null when up to date. Throws when GitHub can't be read (private repo, offline).</summary>
    public async Task<string?> Check(CancellationToken ct)
    {
        _found = await _manager.CheckForUpdatesAsync().WaitAsync(ct);
        return _found?.TargetFullRelease.Version.ToString();
    }

    public Task Download(Action<int> progress, CancellationToken ct) =>
        _manager.DownloadUpdatesAsync(_found ?? throw new InvalidOperationException("Nothing to download"), progress, ct);

    public void ApplyAndRestart() => _manager.ApplyUpdatesAndRestart(_found?.TargetFullRelease);
}
