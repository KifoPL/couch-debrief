using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;
using CouchDebrief.Core;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The UI is English: on a Polish machine numbers still read "2.4", never "2,4" next to CoachLine's "2.4".</summary>
public class InvariantTextTests
{
    static readonly Regex Comma = new(@"\d,\d");

    static void InPolish(Action body)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new("pl-PL");
        try { body(); }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    /// <summary>Every string the dashboard binds to, including the ones inside its lists, after a refresh on pl-PL.</summary>
    [Fact]
    public void Dashboard_numbers_use_a_decimal_point_on_a_Polish_machine() => InPolish(() =>
    {
        var now = new DateTime(2026, 12, 17, 20, 30, 0);
        var vm = new MainViewModel(new Settings())
        {
            History = DashboardFixture.HistoryWithPast(now), Clock = () => now,
            PlaySessions = [new(now.AddHours(-1).AddMinutes(-32), now.AddMinutes(-2)), new(now.AddDays(-1), now.AddDays(-1).AddHours(1.5))],
        };
        vm.Refresh();
        var texts = Texts(vm).ToList();
        Assert.Contains(texts, t => Regex.IsMatch(t, @"\d\.\d")); // there are decimals to check
        Assert.All(texts, t => Assert.DoesNotMatch(Comma, t));
    });

    [Fact]
    public void Verdict_lines_use_a_decimal_point_on_a_Polish_machine() => InPolish(() =>
    {
        var vs = new GameVsUsual(false, 4, [new StatVsUsual("missed_shots", "Missed shots", 4.4, 2.4, true, false)]);
        Assert.Equal("Worse than your usual loss: missed shots 4.4, you average 2.4.", Baseline.Verdict(vs));
    });

    /// <summary>The strings a view model shows: its own string properties and those of the objects in its lists and records.</summary>
    static IEnumerable<string> Texts(object root)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<object>([root]);
        while (todo.Count > 0)
        {
            var o = todo.Pop();
            if (!seen.Add(o)) continue;
            foreach (var p in o.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0))
            {
                object? v;
                try { v = p.GetValue(o); } catch (Exception) { continue; }
                switch (v)
                {
                    case string s: yield return s; break;
                    case IEnumerable items and not string:
                        foreach (var i in items) if (i is string s2) yield return s2; else if (Ours(i)) todo.Push(i!);
                        break;
                    default: if (Ours(v)) todo.Push(v!); break;
                }
            }
        }
        static bool Ours(object? v) => v?.GetType().Namespace?.StartsWith("CouchDebrief", StringComparison.Ordinal) == true
            && v is not Settings;
    }
}

/// <summary>Which change Start-with-Windows makes to the Run value, decided without touching the registry.</summary>
public class StartupRegistrationTests
{
    const string Exe = @"C:\Program Files\CouchDebrief\CouchDebrief.exe";
    static readonly string Command = $"\"{Exe}\" {StartupRegistration.MinimizedArg}";

    [Fact]
    public void Only_a_difference_is_written()
    {
        Assert.Null(StartupRegistration.Change(true, Command, Exe, installed: true)); // already right: no write
        Assert.Equal(Command, StartupRegistration.Change(true, null, Exe, installed: true));
        Assert.Equal(Command, StartupRegistration.Change(true, "\"D:\\old\\CouchDebrief.exe\" --minimized", Exe, installed: true));
        Assert.Equal(Command, StartupRegistration.Change(true, $"\"{Exe}\"", Exe, installed: true)); // args differ
        Assert.Equal("", StartupRegistration.Change(false, Command, Exe, installed: true));
        Assert.Null(StartupRegistration.Change(false, null, Exe, installed: true)); // nothing to delete
        Assert.Null(StartupRegistration.Change(true, null, null, installed: true)); // no path to point at
    }

    /// <summary>
    /// A copy that is not installed (a run from source, a loose test build) never creates, repoints or deletes the entry.
    /// A test build in a temp folder once repointed the installed app's entry at itself, and the folder was cleaned up.
    /// </summary>
    [Theory]
    [InlineData(true, null)]
    [InlineData(true, "\"C:\\Program Files\\CouchDebrief\\CouchDebrief.exe\" --minimized")]
    [InlineData(false, "\"C:\\Program Files\\CouchDebrief\\CouchDebrief.exe\" --minimized")]
    public void A_copy_that_is_not_installed_never_touches_the_entry(bool enabled, string? current)
    {
        Assert.Null(StartupRegistration.Change(enabled, current, @"C:\repo\bin\Debug\CouchDebrief.exe", installed: false));
        Assert.Null(StartupRegistration.Change(enabled, current, @"C:\Users\me\AppData\Local\Temp\aot\CouchDebrief.exe", installed: false));
    }
}
