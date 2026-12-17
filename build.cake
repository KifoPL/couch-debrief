// Build, test and package Couch Debrief. Run with: dotnet tool restore && dotnet cake --target=Package
var target = Argument("target", "Test");
var configuration = Argument("configuration", "Release");
var version = Argument("app-version", "0.1.0-dev");
var commit = Argument("commit", "");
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

// A self-contained single-file exe for Windows x64, next to tools\rrrocket.exe, zipped.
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
    Zip(output, artifacts.CombineWithFilePath($"CouchDebrief-{version}-win-x64.zip"));
});

RunTarget(target);
