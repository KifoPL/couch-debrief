using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App;

/// <summary>One release of GitHub's Copilot runtime: where GitHub keeps it and what the file must be.</summary>
public sealed record CopilotPackage(string Version, Uri Url, long ArchiveBytes, string Sha256, long UnpackedBytes)
{
    /// <summary>The runtime the pinned Microsoft.Copilot.SDK names (a test compares the version). A new SDK version needs all five values again:
    /// size and SHA-256 from the release's SHA256SUMS.txt and file, unpacked size without the voice files.</summary>
    public static readonly CopilotPackage Pinned = new("1.0.128",
        new Uri("https://github.com/github/copilot-cli/releases/download/v1.0.128/github-copilot-1.0.128-win32-x64.tgz"),
        117_697_389, "945145e30e011ffb5d1432485bae7cf49ad72d6d91b5b944653d11bf46bfdda0", 301_399_679);

    /// <summary>Archive and unpacked files side by side, plus 64 MB of headroom.</summary>
    public long SpaceNeeded => ArchiveBytes + UnpackedBytes + 64 * 1024 * 1024;
}

/// <summary>
/// Puts GitHub's Copilot runtime on this PC, straight from GitHub's release, and takes it off again. Everything lives in one root:
/// <c>&lt;version&gt;\</c> is the runtime, and counts only with its <c>.complete</c> mark; <c>*.part</c>, <c>staging-*</c> and <c>trash-*</c> are
/// leftovers. Files in a runtime folder are never deleted in place: a folder nobody has loaded is renamed first, then deleted. So a
/// version folder that is still there is always whole.
/// </summary>
public sealed class CopilotInstaller(string root, CopilotPackage package, HttpMessageHandler? handler = null)
{
    /// <summary>GitHub's release downloads start on the first and redirect to the second; anywhere else is refused.</summary>
    static readonly string[] Hosts = ["github.com", "release-assets.githubusercontent.com"];
    const string LockName = ".lock", MarkName = ".complete";

    // No redirects on its own (each one is checked), no cookies, and the stall timer below instead of one timeout for the whole file.
    readonly HttpClient _http = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };

    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Free bytes on the root's drive; null when Windows can't say (a network folder), then a full disk shows while writing.</summary>
    public Func<long?> FreeSpace { get; init; } = () => Drive(root) is { } drive ? new DriveInfo(drive).AvailableFreeSpace : null;

    /// <summary>Opens each file it writes; tests fill the disk here.</summary>
    public Func<string, FileOptions, FileStream> CreateFile { get; init; } = (path, options) =>
        new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16, options);

    static string? Drive(string path) => Path.GetPathRoot(Path.GetFullPath(path)) is [_, ':', ..] and var drive ? drive[..2] : null;
    /// <summary>"C:", for the line that asks for space.</summary>
    public string DriveName => Drive(root) ?? "the drive";

    string Folder => Path.Combine(root, package.Version);
    string Mark => Path.Combine(Folder, MarkName);
    static string ExeIn(string folder) => Path.Combine(folder, "prebuilds", "win32-x64", "copilot-runtime.exe");
    static string LibraryIn(string folder) => Path.Combine(folder, "prebuilds", "win32-x64", "runtime.node");
    static bool FilesIn(string folder) => File.Exists(ExeIn(folder)) && File.Exists(LibraryIn(folder));

    /// <summary>What COPILOT_CLI_PATH points at. The SDK loads runtime.node from the same folder.</summary>
    public string Exe => ExeIn(Folder);
    public bool IsInstalled => File.Exists(Mark) && FilesIn(Folder);

    /// <summary>
    /// Downloads, verifies and installs, reporting the stage and the percent (a few times a second at most, on a pool thread). Throws
    /// <see cref="RuntimeDownloadException"/>, or <see cref="OperationCanceledException"/>; both leave nothing behind. Another copy of the app
    /// doing the same is waited for, and its result used.
    /// </summary>
    public Task InstallAsync(Action<RuntimeStage, int> report, CancellationToken ct) => Task.Run(async () =>
    {
        try
        {
            using var turn = await LockAsync(ct);
            if (IsInstalled) return;
            Sweep();
            if (Directory.Exists(Folder)) // removed, but another copy still runs it: whole, so it only needs its mark back
            {
                if (Restore()) return;
                throw new RuntimeDownloadException(RuntimeProblem.Other);
            }
            if (FreeSpace() < package.SpaceNeeded) throw new RuntimeDownloadException(RuntimeProblem.DiskFull);

            var staging = Path.Combine(root, $"staging-{Guid.NewGuid():N}");
            try
            {
                // One handle from the first byte to the last read, so nobody changes the file after its check. Windows deletes it with the handle, also when the app is killed.
                await using var archive = CreateFile(Path.Combine(root, $"{package.Version}.part"), FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                await DownloadAsync(archive, report, ct);
                ct.ThrowIfCancellationRequested();
                report(RuntimeStage.Installing, 100);
                await Task.Factory.StartNew(() =>
                {
                    Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; // a game may be running
                    Unpack(archive, staging);
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                ct.ThrowIfCancellationRequested();
                await MoveIntoPlaceAsync(staging);
            }
            finally { TryDelete(staging); }
        }
        catch (IOException e) when ((e.HResult & 0xFFFF) is 112 or 39) { throw new RuntimeDownloadException(RuntimeProblem.DiskFull); } // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL
    }, CancellationToken.None);

    async Task DownloadAsync(FileStream archive, Action<RuntimeStage, int> report, CancellationToken ct)
    {
        report(RuntimeStage.Downloading, 0);
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var response = await Net(() => GetAsync(stall.Token));
        if (response.Content.Headers.ContentLength is { } length && length != package.ArchiveBytes) throw new RuntimeDownloadException(RuntimeProblem.Mismatch);
        await using var body = await Net(() => response.Content.ReadAsStreamAsync(stall.Token));
        var buffer = new byte[1 << 17];
        var (total, shown, since) = (0L, 0, Stopwatch.StartNew());
        while (await Net(() => body.ReadAsync(buffer, stall.Token).AsTask()) is > 0 and var read)
        {
            if ((total += read) > package.ArchiveBytes) throw new RuntimeDownloadException(RuntimeProblem.Mismatch);
            hash.AppendData(buffer, 0, read);
            await archive.WriteAsync(buffer.AsMemory(0, read), ct);
            // Each report redraws a line: a new percent, four times a second at most, so a download costs a running game nothing.
            var percent = (int)(100 * total / package.ArchiveBytes);
            if (percent == shown || since.ElapsedMilliseconds < 250) continue;
            report(RuntimeStage.Downloading, shown = percent);
            since.Restart();
        }
        report(RuntimeStage.Verifying, 100);
        if (total != package.ArchiveBytes || !Convert.ToHexString(hash.GetHashAndReset()).Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new RuntimeDownloadException(RuntimeProblem.Mismatch);

        // One network step: 30 s without an answer is a stall, a broken connection is offline. Disk errors never come through here.
        async Task<T> Net<T>(Func<Task<T>> step)
        {
            stall.CancelAfter(StallTimeout);
            try { return await step(); }
            catch (Exception e) when (e is OperationCanceledException or IOException or HttpRequestException && !ct.IsCancellationRequested)
            {
                throw new RuntimeDownloadException(stall.IsCancellationRequested ? RuntimeProblem.Stalled : RuntimeProblem.Offline);
            }
        }
    }

    async Task<HttpResponseMessage> GetAsync(CancellationToken ct)
    {
        var url = package.Url;
        for (var hop = 0; hop < 5; hop++)
        {
            if (url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || !Hosts.Contains(url.Host, StringComparer.OrdinalIgnoreCase)) break;
            var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.IsSuccessStatusCode) return response;
            var next = (int)response.StatusCode is >= 300 and < 400 ? response.Headers.Location : null;
            response.Dispose();
            if (next is null) break;
            url = new Uri(url, next);
        }
        throw new RuntimeDownloadException(RuntimeProblem.Other);
    }

    /// <summary>Unpacks without the archive's top folder and without the voice files, which the SDK never reads. LICENSE.md stays with the rest.</summary>
    void Unpack(Stream archive, string staging)
    {
        archive.Position = 0;
        var inside = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(staging);
        using var gzip = new GZipStream(archive, CompressionMode.Decompress, leaveOpen: true);
        using var tar = new TarReader(gzip);
        while (tar.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is TarEntryType.Directory or TarEntryType.GlobalExtendedAttributes) continue; // files bring their folders
            var parts = entry.Name.Split('/', '\\');
            var target = Path.GetFullPath(Path.Combine(staging, Path.Combine(parts[1..])));
            // Only plain files, only under the staging folder: no links, "..", drive letters, absolute paths or alternate streams.
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || parts.Length < 2 || parts[0].Length == 0
                || parts.Contains("..") || entry.Name.Contains(':') || !target.StartsWith(inside, StringComparison.OrdinalIgnoreCase))
                throw new RuntimeDownloadException(RuntimeProblem.Mismatch);
            if (parts is [_, "prebuilds", _, var name, ..] && name.StartsWith("copilot-voice", StringComparison.Ordinal)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var file = CreateFile(target, FileOptions.None);
            entry.DataStream?.CopyTo(file);
            file.Flush(flushToDisk: true); // the rename below may outlive a power cut; the files must too
        }
        if (!FilesIn(staging) || !File.Exists(Path.Combine(staging, "LICENSE.md"))) throw new RuntimeDownloadException(RuntimeProblem.Other);
        WriteMark(Path.Combine(staging, MarkName));
    }

    static void WriteMark(string path)
    {
        using var mark = File.Create(path);
        mark.Flush(flushToDisk: true);
    }

    async Task MoveIntoPlaceAsync(string staging)
    {
        for (var tries = 0; ; tries++)
        {
            try { Directory.Move(staging, Folder); return; }
            // An antivirus reading the new files holds the folder for a moment.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 20) { await Task.Delay(250); }
        }
    }

    /// <summary>
    /// Takes the runtime off this PC: the mark goes at once, so it no longer counts as installed. False when the files are in use
    /// (<paramref name="loaded"/>: by this process); they go at the next start, and until then <see cref="Restore"/> brings it back.
    /// </summary>
    public bool Remove(bool loaded)
    {
        try { File.Delete(Mark); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (loaded || !TryTrash(Folder)) return !Directory.Exists(Folder);
        _ = SweepAsync(); // 287 MB of deleting stays off the UI thread
        return true;
    }

    /// <summary>Undoes <see cref="Remove"/> while the files are still there. False when they are not.</summary>
    public bool Restore()
    {
        try
        {
            if (!FilesIn(Folder)) return false;
            WriteMark(Mark);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>On start: deletes other versions, a removed runtime and what a crash left. Skipped while another copy is installing; what another
    /// copy has loaded stays until the next start.</summary>
    public Task SweepAsync() => Task.Run(() =>
    {
        try
        {
            if (!Directory.Exists(root)) return;
            using var turn = TryLock();
            if (turn is not null) Sweep();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the next start tries again
    });

    void Sweep()
    {
        foreach (var file in Directory.GetFiles(root))
            if (Path.GetFileName(file) != LockName) TryDelete(file);
        foreach (var folder in Directory.GetDirectories(root))
        {
            var name = Path.GetFileName(folder);
            if (name.StartsWith("trash-", StringComparison.Ordinal) || name.StartsWith("staging-", StringComparison.Ordinal)) TryDelete(folder);
            else if (name != package.Version || !IsInstalled) TryTrash(folder, delete: true);
        }
    }

    bool TryTrash(string folder, bool delete = false)
    {
        var trash = Path.Combine(root, $"trash-{Guid.NewGuid():N}");
        try
        {
            // Windows renames a folder even while a process runs a dll in it, which would pull the other files from under that process.
            // It never opens a loaded dll for writing, so that tells.
            var library = LibraryIn(folder);
            if (File.Exists(library)) using (File.Open(library, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            Directory.Move(folder, trash);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        if (delete) TryDelete(trash);
        return true;
    }

    static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); else File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>One installer or sweep at a time, across every running copy of the app; Windows lets go of it when a process dies.</summary>
    FileStream? TryLock()
    {
        Directory.CreateDirectory(root);
        try { return new FileStream(Path.Combine(root, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException e) when ((e.HResult & 0xFFFF) is 32 or 33) { return null; } // held by another copy
    }

    async Task<FileStream> LockAsync(CancellationToken ct)
    {
        for (; ; await Task.Delay(300, ct))
            if (TryLock() is { } turn) return turn;
    }
}
