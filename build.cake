// Build, test and package Couch Debrief. Run with: dotnet tool restore && dotnet cake --target=Package
var target = Argument("target", "Test");
var configuration = Argument("configuration", "Release");
var version = Argument("app-version", "0.1.0-dev");
var commit = Argument("commit", "");
var channel = Argument("channel", "win"); // Velopack channel: "win" for tagged releases, "dev" for builds of develop
var artifacts = MakeAbsolute(Directory("artifacts"));

DotNetMSBuildSettings Props() => new DotNetMSBuildSettings()
    .WithProperty("Version", version)
    .WithProperty("SourceRevisionId", commit);

// GitHub's Copilot runtime is closed source and must never be in anything we build or publish (issue 82): the app downloads
// it from GitHub when a player picks Copilot. Only Microsoft.Copilot.SDK.dll, which is MIT, belongs in a build.
var copilotRuntime = new System.Text.RegularExpressions.Regex(
    @"(^|/)(copilot[^/]*\.(exe|dll|node)|\.copilot-[^/]*|copilot-sdk/.*|prebuilds/.*|copilot-runtime/.*|runtimes/[^/]+/native/.*|[^/]*\.node|github-copilot-[^/]*)$",
    System.Text.RegularExpressions.RegexOptions.IgnoreCase);

void NoCopilotRuntime(string where, IEnumerable<string> files)
{
    var all = files.Select(f => f.Replace('\\', '/')).ToList();
    if (all.Count == 0) throw new Exception($"{where} has no files to check for the Copilot runtime");
    var found = all.Where(f => copilotRuntime.IsMatch(f)).ToList();
    if (found.Count > 0)
        throw new Exception($"{where} holds the GitHub Copilot runtime, which must not ship: {string.Join(", ", found.Take(5))} ({found.Count} files). "
            + "Is CopilotSkipCliDownload still set in Directory.Build.props? Files from an older build go when you delete bin.");
    Information($"No Copilot runtime in {where} ({all.Count} files)");
}

// The check checks itself on every build: the runtime's plain text files must stop it too, the app's own files must not.
foreach (var (file, stops) in new[]
{
    ("copilot-runtime/1.0.128/definitions/a.yaml", true), ("current/copilot-runtime/1.0.128/LICENSE.md", true), ("runtimes/win-x64/native/definitions/a.yaml", true),
    ("current/runtimes/win-x64/native/runtime.node", true), ("prebuilds/win32-x64/copilot-runtime.exe", true), ("copilot_runtime.dll", true),
    ("current/CouchDebrief.exe", false), ("Microsoft.Copilot.SDK.dll", false), ("current/libSkiaSharp.dll", false), ("current/tools/rrrocket.exe", false),
})
    if (copilotRuntime.IsMatch(file) != stops) throw new Exception($"The Copilot runtime check is wrong about {file}");

void NoCopilotRuntimeIn(DirectoryPath folder) => NoCopilotRuntime(folder.FullPath,
    System.IO.Directory.GetFiles(folder.FullPath, "*", System.IO.SearchOption.AllDirectories).Select(f => System.IO.Path.GetRelativePath(folder.FullPath, f)));

// Portable.zip, the update packages (.nupkg) and Setup.exe, which is a small installer with the same package appended.
void NoCopilotRuntimeInPacked(FilePath file)
{
    var bytes = System.IO.File.ReadAllBytes(file.FullPath);
    var end = bytes.AsSpan().LastIndexOf(new byte[] { 0x50, 0x4B, 5, 6 }); // the zip's end record: directory size at 12, its offset at 16
    if (end < 0) throw new Exception($"{file} has no package in it to check for the Copilot runtime");
    var start = end - BitConverter.ToInt32(bytes, end + 12) - BitConverter.ToInt32(bytes, end + 16);
    using var zip = new System.IO.Compression.ZipArchive(new System.IO.MemoryStream(bytes, start, bytes.Length - start));
    NoCopilotRuntime(file.GetFilename().ToString(), zip.Entries.Select(e => e.FullName));
}

Task("Clean").Does(() =>
{
    EnsureDirectoryExists(artifacts);
    CleanDirectory(artifacts);
});

Task("Build").IsDependentOn("Clean").Does(() =>
{
    DotNetBuild("CouchDebrief.slnx", new DotNetBuildSettings { Configuration = configuration, MSBuildSettings = Props() });
    NoCopilotRuntimeIn($"src/CouchDebrief.App/bin/{configuration}");
});

Task("Test").IsDependentOn("Build").Does(() =>
    DotNetTest("CouchDebrief.slnx", new DotNetTestSettings { Configuration = configuration, NoBuild = true }));

// A Native AOT exe for Windows x64 (no JIT, starts fast, small and steady memory), next to tools\rrrocket.exe and the
// native SkiaSharp/HarfBuzz/ANGLE dlls, packed by Velopack into
// artifacts\releases: CouchDebrief-<channel>-Setup.exe, CouchDebrief-<channel>-Portable.zip and the release files.
Task("Package").IsDependentOn("Test").Does(() =>
{
    var output = artifacts.Combine("CouchDebrief");
    DotNetPublish("src/CouchDebrief.App/CouchDebrief.App.csproj", new DotNetPublishSettings
    {
        Configuration = configuration,
        Runtime = "win-x64",
        SelfContained = true, // PublishAot is set in the project
        OutputDirectory = output,
        MSBuildSettings = Props().WithProperty("DebugType", "none"),
        // The AOT linker finds the C++ build tools with vswhere, which is not always on PATH.
        EnvironmentVariables = new Dictionary<string, string>
        {
            ["PATH"] = $"{EnvironmentVariable("PATH")};{EnvironmentVariable("ProgramFiles(x86)")}\\Microsoft Visual Studio\\Installer",
        },
    });
    DeleteFiles(GetFiles($"{output}/*.pdb")); // native symbol files: the exe's (~460 MB) and SkiaSharp/HarfBuzz's (~110 MB)
    // Publish doesn't pick up rrrocket.exe from the referenced project reliably, so copy it from the build output.
    var rrrocket = File($"src/CouchDebrief.RocketLeague/bin/{configuration}/net10.0/tools/rrrocket.exe");
    if (!FileExists(rrrocket)) throw new Exception($"{rrrocket} is missing; the Build task should have downloaded it");
    CopyFileToDirectory(rrrocket, output.Combine("tools"));
    NoCopilotRuntimeIn(output);
    var exit = StartProcess("dotnet", new ProcessSettings
    {
        Arguments = new ProcessArgumentBuilder().Append("vpk pack --packId CouchDebrief --packTitle").AppendQuoted("Couch Debrief")
            .Append($"--packVersion {version} --channel {channel} --runtime win-x64 --mainExe CouchDebrief.exe --shortcuts StartMenuRoot")
            .Append("--packDir").AppendQuoted(output.FullPath)
            .Append("--icon").AppendQuoted(MakeAbsolute(File("src/CouchDebrief.App/Assets/couch-debrief.ico")).FullPath)
            .Append("--outputDir").AppendQuoted(artifacts.Combine("releases").FullPath),
    });
    if (exit != 0) throw new Exception($"vpk pack failed with exit code {exit}");
    foreach (var kind in new[] { "*-Setup.exe", "*-Portable.zip", "*.nupkg" })
    {
        var packed = GetFiles($"{artifacts}/releases/{kind}");
        if (packed.Count == 0) throw new Exception($"vpk pack made no {kind}");
        foreach (var file in packed) NoCopilotRuntimeInPacked(file);
    }
});

RunTarget(target);
