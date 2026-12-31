using System.Runtime.CompilerServices;
using CouchDebrief.App;

namespace CouchDebrief.Tests;

/// <summary>What a test makes the app note goes to the temp folder, never to the app.log of whoever runs the tests.</summary>
static class NoRealLog
{
    [ModuleInitializer]
    internal static void Set() => CrashLog.NotesPath = Path.Combine(Path.GetTempPath(), "couch-debrief-tests", "app.log");
}
