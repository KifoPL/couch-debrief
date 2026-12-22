using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.Tests;

/// <summary>The Copilot download on a real (temporary) folder, with a small archive and a fake GitHub. Never the network.</summary>
public sealed class CopilotInstallerTests : IDisposable
{
    const string Exe = "package/prebuilds/win32-x64/copilot-runtime.exe", Node = "package/prebuilds/win32-x64/runtime.node";
    static readonly (string, string)[] Good =
    [
        ("package/LICENSE.md", "GitHub Copilot CLI License"), (Exe, "exe"), (Node, "node"), ("package/definitions/a.yaml", "a"),
        ("package/prebuilds/win32-x64/copilot-voice.exe", "voice"), ("package/prebuilds/win32-x64/copilot-voice-assets.1/x.bin", "voice"),
    ];

    readonly string _root = Path.Combine(Path.GetTempPath(), $"couch-copilot-{Guid.NewGuid():N}");
    readonly List<(RuntimeStage Stage, int Percent)> _reports = [];
    readonly List<Uri> _asked = [];

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    static byte[] Tgz(IEnumerable<(string Name, string Text)> files, TarEntry? extra = null)
    {
        var bytes = new MemoryStream();
        using (var tar = new TarWriter(new GZipStream(bytes, CompressionLevel.Fastest)))
        {
            foreach (var (name, text) in files) tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)) });
            if (extra is not null) tar.WriteEntry(extra);
        }
        return bytes.ToArray();
    }

    static CopilotPackage Package(byte[] archive, string version = "1.2.3") =>
        new(version, new Uri("https://github.com/github/copilot-cli/releases/download/v1/a.tgz"), archive.Length, Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant(), 1000);

    sealed class FakeGitHub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => answer(request, ct);
    }

    static HttpResponseMessage File200(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    static HttpResponseMessage To(string url) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(url) } };

    CopilotInstaller Installer(CopilotPackage package, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer, TimeSpan? stall = null, long? free = null) =>
        new(_root, package, new FakeGitHub((r, ct) => { lock (_asked) _asked.Add(r.RequestUri!); return answer(r, ct); }))
        {
            StallTimeout = stall ?? TimeSpan.FromSeconds(30), FreeSpace = () => free,
        };

    CopilotInstaller Serving(byte[] archive, string version = "1.2.3") => Installer(Package(archive, version), (_, _) => Task.FromResult(File200(archive)));

    Task Install(CopilotInstaller installer, CancellationToken ct = default) => installer.InstallAsync((s, p) => { lock (_reports) _reports.Add((s, p)); }, ct);

    string[] Left() => Directory.Exists(_root) ? [.. Directory.GetFileSystemEntries(_root).Select(p => Path.GetFileName(p)!).Where(n => n != ".lock")] : [];

    async Task Fails(CopilotInstaller installer, RuntimeProblem problem)
    {
        var e = await Assert.ThrowsAsync<RuntimeDownloadException>(() => Install(installer));
        Assert.Equal(problem, e.Problem);
        Assert.False(installer.IsInstalled);
        Assert.Empty(Left());
    }

    /// <summary>A body that never says how long it is, one chunk at a time; then ends, breaks or hangs.</summary>
    sealed class Body(byte[] bytes, int chunk = 1 << 16, Exception? then = null, bool hang = false) : Stream
    {
        int _at;
        public readonly TaskCompletionSource Drained = new();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var n = Math.Min(Math.Min(chunk, buffer.Length), bytes.Length - _at);
            if (n > 0) { bytes.AsMemory(_at, n).CopyTo(buffer); _at += n; return n; }
            Drained.TrySetResult();
            if (hang) await Task.Delay(Timeout.Infinite, ct);
            return then is null ? 0 : throw then;
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    static Task<HttpResponseMessage> Streaming(Body body) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) });

    [Fact]
    public void The_pinned_runtime_is_the_one_the_sdk_names()
    {
        var sdk = typeof(CopilotInstaller).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "CopilotCliVersion").Value;
        Assert.Equal(sdk, CopilotPackage.Pinned.Version);
        Assert.Equal($"https://github.com/github/copilot-cli/releases/download/v{sdk}/github-copilot-{sdk}-win32-x64.tgz", CopilotPackage.Pinned.Url.ToString());
        Assert.Equal(64, CopilotPackage.Pinned.Sha256.Length);
    }

    [Fact]
    public async Task Installs_every_file_but_the_voice_ones_with_the_license_and_nothing_left_over()
    {
        var installer = Serving(Tgz(Good));
        Assert.False(installer.IsInstalled);
        await Install(installer);

        Assert.True(installer.IsInstalled);
        Assert.Equal(["1.2.3"], Left());
        var folder = Path.Combine(_root, "1.2.3");
        Assert.Equal(Path.Combine(folder, "prebuilds", "win32-x64", "copilot-runtime.exe"), installer.Exe);
        Assert.Equal("GitHub Copilot CLI License", File.ReadAllText(Path.Combine(folder, "LICENSE.md")));
        Assert.Equal("node", File.ReadAllText(Path.Combine(folder, "prebuilds", "win32-x64", "runtime.node")));
        Assert.DoesNotContain(Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories), p => p.Contains("voice"));
        Assert.Equal([RuntimeStage.Downloading, RuntimeStage.Verifying, RuntimeStage.Installing], _reports.Select(r => r.Stage).Distinct());

        await Install(installer); // already here: no second request
        Assert.Single(_asked);
    }

    [Fact]
    public async Task Follows_githubs_redirect_to_its_release_files_without_credentials()
    {
        var archive = Tgz(Good);
        var installer = Installer(Package(archive), (r, _) =>
        {
            Assert.Null(r.Headers.Authorization);
            Assert.False(r.Headers.Contains("Cookie"));
            return Task.FromResult(r.RequestUri!.Host == "github.com" ? To("https://release-assets.githubusercontent.com/x?sig=1") : File200(archive));
        });
        await Install(installer);
        Assert.True(installer.IsInstalled);
        Assert.Equal(2, _asked.Count);
    }

    [Theory]
    [InlineData("https://evil.example/a.tgz")]
    [InlineData("https://github.com.evil.example/a.tgz")]
    [InlineData("http://github.com/a.tgz")]
    [InlineData("https://github.com:8443/a.tgz")]
    public async Task A_redirect_anywhere_else_is_refused(string url)
    {
        var archive = Tgz(Good);
        await Fails(Installer(Package(archive), (r, _) => Task.FromResult(r.RequestUri == Package(archive).Url ? To(url) : File200(archive))), RuntimeProblem.Other);
        Assert.Single(_asked); // the other place was never contacted
    }

    [Fact]
    public async Task Endless_redirects_and_a_missing_file_end_in_a_plain_failure()
    {
        var package = Package(Tgz(Good));
        await Fails(Installer(package, (r, _) => Task.FromResult(To(r.RequestUri!.ToString()))), RuntimeProblem.Other);
        await Fails(Installer(package, (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))), RuntimeProblem.Other);
    }

    [Fact]
    public async Task A_wrong_size_or_hash_is_refused()
    {
        var archive = Tgz(Good);
        var package = Package(archive);
        await Fails(Installer(package, (_, _) => Task.FromResult(File200(archive[..^1]))), RuntimeProblem.Mismatch); // the size GitHub states
        await Fails(Installer(package, (_, _) => Streaming(new Body(archive[..^1]))), RuntimeProblem.Mismatch); // the size that arrives
        await Fails(Installer(package, (_, _) => Streaming(new Body([.. archive, 0]))), RuntimeProblem.Mismatch);
        byte[] changed = [.. archive];
        changed[^9] ^= 1;
        await Fails(Installer(package, (_, _) => Task.FromResult(File200(changed))), RuntimeProblem.Mismatch);
    }

    [Theory]
    [InlineData("package/../../escaped.txt")]
    [InlineData("../escaped.txt")]
    [InlineData("package/..\\..\\escaped.txt")]
    [InlineData("/package/escaped.txt")]
    [InlineData("package/C:/escaped.txt")]
    [InlineData("package//escaped/../../../x.txt")]
    [InlineData("package/LICENSE.md:stream")]
    [InlineData("escaped.txt")]
    public async Task An_entry_outside_the_folder_is_refused(string name) => await Fails(Serving(Tgz([.. Good, (name, "x")])), RuntimeProblem.Mismatch);

    [Theory]
    [InlineData(TarEntryType.SymbolicLink)]
    [InlineData(TarEntryType.HardLink)]
    public async Task A_link_is_refused(TarEntryType type) =>
        await Fails(Serving(Tgz(Good, new PaxTarEntry(type, "package/link") { LinkName = "package/LICENSE.md" })), RuntimeProblem.Mismatch);

    [Fact]
    public async Task An_archive_without_the_runtime_or_its_license_does_not_install()
    {
        await Fails(Serving(Tgz(Good.Where(f => f.Item1 != Node))), RuntimeProblem.Other);
        await Fails(Serving(Tgz(Good.Where(f => !f.Item1.EndsWith("LICENSE.md")))), RuntimeProblem.Other);
    }

    [Fact]
    public async Task Offline_and_a_connection_that_breaks_say_offline()
    {
        var archive = Tgz(Good);
        await Fails(Installer(Package(archive), (_, _) => throw new HttpRequestException("No such host is known.")), RuntimeProblem.Offline);
        await Fails(Installer(Package(archive), (_, _) => Streaming(new Body(archive[..100], then: new IOException("reset")))), RuntimeProblem.Offline);
    }

    [Fact]
    public async Task Nothing_arriving_is_a_stall()
    {
        var archive = Tgz(Good);
        var quick = TimeSpan.FromMilliseconds(60);
        await Fails(Installer(Package(archive), async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return null!; }, quick), RuntimeProblem.Stalled);
        await Fails(Installer(Package(archive), (_, _) => Streaming(new Body(archive[..100], hang: true)), quick), RuntimeProblem.Stalled);
    }

    /// <summary>A file on a disk with room for this many more bytes.</summary>
    sealed class FullDisk(string path, FileOptions options, int room) : FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, options)
    {
        int _room = room;
        void Take(int n) { if ((_room -= n) < 0) throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)); }
        public override void Write(byte[] buffer, int offset, int count) { Take(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Take(buffer.Length); base.Write(buffer); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) { Take(buffer.Length); return base.WriteAsync(buffer, ct); }
    }

    [Theory]
    [InlineData(".part", RuntimeStage.Downloading)]
    [InlineData("a.yaml", RuntimeStage.Installing)]
    public async Task A_disk_that_fills_up_while_writing_says_so_and_leaves_nothing(string file, RuntimeStage last)
    {
        var archive = Tgz(Good);
        var installer = new CopilotInstaller(_root, Package(archive), new FakeGitHub((_, _) => Streaming(new Body(archive, chunk: 100))))
        {
            FreeSpace = () => null, // Windows can't say, or something else took the space meanwhile
            CreateFile = (path, options) => new FullDisk(path, options, path.EndsWith(file) ? file == ".part" ? 150 : 0 : int.MaxValue),
        };
        await Fails(installer, RuntimeProblem.DiskFull);
        Assert.Equal(last, _reports[^1].Stage);
    }

    [Fact]
    public async Task A_full_disk_shows_before_anything_is_downloaded()
    {
        var package = Package(Tgz(Good));
        await Fails(Installer(package, (_, _) => throw new InvalidOperationException(), free: package.SpaceNeeded - 1), RuntimeProblem.DiskFull);
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task Cancel_leaves_nothing_behind()
    {
        var archive = Tgz(Good);
        var body = new Body(archive[..100], hang: true);
        using var cts = new CancellationTokenSource();
        var installer = Installer(Package(archive), (_, _) => Streaming(body));
        var run = Install(installer, cts.Token);
        await body.Drained.Task;
        Assert.Equal(["1.2.3.part"], Left());
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Empty(Left());
        Assert.False(installer.IsInstalled);
    }

    /// <summary>A folder with every runtime file, as a crash or a removal may leave it.</summary>
    void Put(string folder, bool mark)
    {
        var native = Directory.CreateDirectory(Path.Combine(_root, folder, "prebuilds", "win32-x64")).FullName;
        File.WriteAllText(Path.Combine(native, "copilot-runtime.exe"), "exe");
        File.WriteAllText(Path.Combine(native, "runtime.node"), "node");
        if (mark) File.WriteAllText(Path.Combine(_root, folder, ".complete"), "");
    }

    FileStream Hold(string folder) => new(Path.Combine(_root, folder, "prebuilds", "win32-x64", "runtime.node"), FileMode.Open, FileAccess.Read, FileShare.Read);

    [Fact]
    public async Task After_a_crash_nothing_reads_as_installed_and_the_next_start_clears_it()
    {
        Put("staging-1", mark: true);
        Put("trash-1", mark: true);
        Put("1.2.3", mark: false);
        File.WriteAllText(Path.Combine(_root, "1.2.3.part"), "half");
        var installer = Serving(Tgz(Good));
        Assert.False(installer.IsInstalled);
        await installer.SweepAsync();
        Assert.Empty(Left());
    }

    [Fact]
    public async Task A_new_pinned_version_replaces_the_old_one_and_one_in_use_goes_at_a_later_start()
    {
        await Install(Serving(Tgz(Good), "1.2.3"));
        var next = Serving(Tgz(Good), "1.3.0");
        Assert.False(next.IsInstalled);
        using (Hold("1.2.3")) // another copy of the app has it loaded
        {
            await next.SweepAsync();
            Assert.True(Serving(Tgz(Good), "1.2.3").IsInstalled); // untouched, not half deleted
            await Install(next);
            Assert.True(next.IsInstalled);
        }
        await next.SweepAsync();
        Assert.Equal(["1.3.0"], Left());
        Assert.True(next.IsInstalled);
    }

    [Fact]
    public async Task Remove_deletes_at_once_when_nothing_uses_it()
    {
        var installer = Serving(Tgz(Good));
        await Install(installer);
        Assert.True(installer.Remove(loaded: false));
        Assert.False(installer.IsInstalled);
        for (var i = 0; i < 100 && Left().Length > 0; i++) { await Task.Delay(50); }
        Assert.Empty(Left());
        Assert.False(installer.Restore());
    }

    [Theory]
    [InlineData(true)] // this process runs it
    [InlineData(false)] // another copy does: Windows refuses
    public async Task Remove_in_use_unmarks_it_keeps_the_files_whole_and_can_be_taken_back(bool loaded)
    {
        var installer = Serving(Tgz(Good));
        await Install(installer);
        using (var held = loaded ? null : Hold("1.2.3"))
        {
            Assert.False(installer.Remove(loaded));
            Assert.False(installer.IsInstalled);
            Assert.True(installer.Restore());
            Assert.True(installer.IsInstalled);
            Assert.False(installer.Remove(loaded));
        }
        await Serving(Tgz(Good)).SweepAsync(); // the next start
        Assert.Empty(Left());
    }

    [Fact]
    public async Task A_loaded_runtime_is_never_moved_away_from_the_process_that_runs_it()
    {
        // Windows lets a folder be renamed while a dll in it is loaded, so the rename alone does not tell.
        Put("1.2.3", mark: true);
        var library = Path.Combine(_root, "1.2.3", "prebuilds", "win32-x64", "runtime.node");
        File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), library, overwrite: true);
        var loaded = System.Runtime.InteropServices.NativeLibrary.Load(library);
        try
        {
            await Serving(Tgz(Good), "1.3.0").SweepAsync(); // a newer copy of the app starts
            Assert.Equal(["1.2.3"], Left());
            var installer = Serving(Tgz(Good));
            Assert.False(installer.Remove(loaded: false)); // another copy removes it
            Assert.True(File.Exists(library));
            Assert.True(installer.Restore());
        }
        finally { System.Runtime.InteropServices.NativeLibrary.Free(loaded); }
        await Serving(Tgz(Good), "1.3.0").SweepAsync();
        Assert.Empty(Left());
    }

    [Fact]
    public async Task A_removed_runtime_another_copy_still_runs_is_taken_back_without_a_download()
    {
        Put("1.2.3", mark: false);
        using var held = Hold("1.2.3");
        var installer = Installer(Package(Tgz(Good)), (_, _) => throw new InvalidOperationException());
        await Install(installer);
        Assert.True(installer.IsInstalled);
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task Two_copies_of_the_app_download_once()
    {
        var archive = Tgz(Good);
        var gate = new TaskCompletionSource();
        async Task<HttpResponseMessage> Answer(HttpRequestMessage r, CancellationToken ct) { await gate.Task; return File200(archive); }
        var (a, b) = (Installer(Package(archive), Answer), Installer(Package(archive), Answer));
        var both = Task.WhenAll(Install(a), Install(b));
        await a.SweepAsync(); // a third copy starting meanwhile leaves their files alone
        gate.SetResult();
        await both;
        Assert.True(a.IsInstalled && b.IsInstalled);
        Assert.Single(_asked);
        Assert.Equal(["1.2.3"], Left());
    }

    [Fact]
    public async Task A_fast_download_reports_a_few_times_not_once_per_chunk()
    {
        var archive = Tgz([.. Good, ("package/big.bin", Convert.ToHexString(RandomNumberGenerator.GetBytes(200_000)))]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Install(Installer(Package(archive), (_, _) => Streaming(new Body(archive, chunk: archive.Length / 400))));
        var downloading = _reports.Count(r => r.Stage == RuntimeStage.Downloading);
        Assert.InRange(downloading, 1, 2 + clock.ElapsedMilliseconds / 250);
    }
}
