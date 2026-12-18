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

Task("Clean").Does(() =>
{
    EnsureDirectoryExists(artifacts);
    CleanDirectory(artifacts);
});

Task("Build").IsDependentOn("Clean").Does(() =>
    DotNetBuild("CouchDebrief.slnx", new DotNetBuildSettings { Configuration = configuration, MSBuildSettings = Props() }));

Task("Test").IsDependentOn("Build").Does(() =>
    DotNetTest("CouchDebrief.slnx", new DotNetTestSettings { Configuration = configuration, NoBuild = true }));

// A self-contained single-file exe for Windows x64, next to tools\rrrocket.exe, packed by Velopack into
// artifacts\releases: CouchDebrief-<channel>-Setup.exe, CouchDebrief-<channel>-Portable.zip and the release files.
Task("Package").IsDependentOn("Test").Does(() =>
{
    var output = artifacts.Combine("CouchDebrief");
    DotNetPublish("src/CouchDebrief.App/CouchDebrief.App.csproj", new DotNetPublishSettings
    {
        Configuration = configuration,
        Runtime = "win-x64",
        SelfContained = true,
        PublishSingleFile = true,
        OutputDirectory = output,
        MSBuildSettings = Props()
            .WithProperty("IncludeNativeLibrariesForSelfExtract", "true")
            .WithProperty("DebugType", "none"),
    });
    DeleteFiles(GetFiles($"{output}/*.pdb")); // native symbol files from SkiaSharp/HarfBuzz, ~110 MB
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
            .Append("--outputDir").AppendQuoted(artifacts.Combine("releases").FullPath),
    });
    if (exit != 0) throw new Exception($"vpk pack failed with exit code {exit}");
});

RunTarget(target);
