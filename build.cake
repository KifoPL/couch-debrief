// Build, test and package Couch Debrief. Run with: dotnet tool restore && dotnet cake --target=Package
var target = Argument("target", "Test");
var configuration = Argument("configuration", "Release");
var version = Argument("app-version", "0.1.0-dev");
var commit = Argument("commit", "");
var channel = Argument("channel", "win"); // Velopack channel: "win" for tagged releases, "dev" for builds of develop
// Azure Trusted Signing metadata (endpoint, account, certificate profile, as JSON). Given, vpk signs every exe it packs and the
// installer, so SmartScreen knows the publisher. Empty (local builds, forks) packs unsigned.
var signMetadata = Argument("sign-metadata", "");
var artifacts = MakeAbsolute(Directory("artifacts"));

DotNetMSBuildSettings Props() => new DotNetMSBuildSettings()
    .WithProperty("Version", version)
    .WithProperty("SourceRevisionId", commit);

Task("Clean").Does(() =>
{
    EnsureDirectoryExists(artifacts);
    CleanDirectory(artifacts);
});

Task("Build").IsDependentOn("Clean").Does(() =>
    DotNetBuild("CouchDebrief.slnx", new DotNetBuildSettings { Configuration = configuration, MSBuildSettings = Props() }));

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
    var exit = StartProcess("dotnet", new ProcessSettings
    {
        Arguments = new ProcessArgumentBuilder().Append("vpk pack --packId CouchDebrief --packTitle").AppendQuoted("Couch Debrief")
            .Append($"--packVersion {version} --channel {channel} --runtime win-x64 --mainExe CouchDebrief.exe --shortcuts StartMenuRoot")
            .Append("--packDir").AppendQuoted(output.FullPath)
            .Append("--icon").AppendQuoted(MakeAbsolute(File("src/CouchDebrief.App/Assets/couch-debrief.ico")).FullPath)
            .Append("--outputDir").AppendQuoted(artifacts.Combine("releases").FullPath)
            .Append(signMetadata.Length > 0 ? $"--azureTrustedSignFile \"{MakeAbsolute(File(signMetadata)).FullPath}\"" : ""),
    });
    if (exit != 0) throw new Exception($"vpk pack failed with exit code {exit}");
});

RunTarget(target);
