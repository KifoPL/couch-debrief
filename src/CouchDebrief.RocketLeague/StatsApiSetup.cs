using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CouchDebrief.Core;

namespace CouchDebrief.RocketLeague;

/// <summary><c>NoFolder</c>: the game's Config folder is not there. <c>Locked</c>: the file cannot be read or written, or its
/// encoding cannot be kept; it is as it was.
/// <c>NotSaved</c>: the app's own settings cannot be saved, so the file is as it was too.</summary>
public enum StatsApiSetupResult { Ok, NoFolder, Locked, NotSaved }

/// <summary>
/// Turns Rocket League's Stats API on and off in <c>TAStatsAPI.ini</c> (see <see cref="RocketLeague.StatsApiFile"/>). It changes the
/// value <c>PacketSendRate</c>, adds a missing <c>Port</c> when it turns the API on, and leaves the rest of the file alone. The game reads the file only when it starts.
/// </summary>
public sealed class StatsApiSetup(string file)
{
    public const int DefaultPort = 49123;
    const string Section = "[TAGame.MatchStatsExporter_TA]";
    const string RateKey = "PacketSendRate";
    const string PortKey = "Port";
    const string OnRate = "1"; // events come at once at any rate above 0, so the lowest one is enough

    /// <summary>
    /// Does any feature need the API? The one place that knows: a feature that uses the API adds its setting here, and that
    /// setting is on only after the player said yes.
    /// </summary>
    public static bool NeededBy(Settings settings) => settings.SaveReminder || settings.ShowMe;

    public string FilePath => file;

    /// <summary><see cref="NeededBy"/>, which tests replace.</summary>
    public Func<Settings, bool> Needed { get; init; } = NeededBy;

    /// <summary>
    /// Goes from the settings <paramref name="now"/> in use to the <paramref name="wanted"/> ones and makes the file match: turns the
    /// API on, or puts back the rate from before if the app turned it on. A rate the player set is never touched. Without a need,
    /// now or before, it does not open the file.
    /// It saves the settings itself, through <paramref name="save"/>, because the order matters: the old rate is saved before the file
    /// changes, so an app that stops in between never takes its own rate for the player's.
    /// The old rate comes from <paramref name="now"/>; the one in <paramref name="wanted"/> does not count.
    /// Returns the settings to use from here on: the wanted ones after <c>Ok</c>, <paramref name="now"/> after a failure. One exception:
    /// turning off counts even with <c>NoFolder</c> or <c>Locked</c>. The settings then still hold the old rate, so the next call tries again.
    /// </summary>
    public (StatsApiSetupResult Result, Settings Settings) Apply(Settings now, Settings wanted, Func<Settings, bool> save)
    {
        var saved = now;
        var needed = Needed(wanted);
        var previous = now.StatsApiPreviousRate;
        wanted = wanted with { StatsApiPreviousRate = previous };
        if (!needed && previous is null) return Keep(wanted) ? (StatsApiSetupResult.Ok, wanted) : (StatsApiSetupResult.NotSaved, now);
        try
        {
            if (!Directory.Exists(Path.GetDirectoryName(file))) return Failed(StatsApiSetupResult.NoFolder);
            var existed = File.Exists(file);
            var (bom, encoding, text) = Read();
            var old = Value(text, RateKey);
            var rate = Rate(old);
            var changed = text;
            if (needed && !(rate > 0))
            {
                // The game may have written the file again and lost the change: the rate from before is the first one.
                previous ??= string.IsNullOrEmpty(old) ? "0" : old;
                if (!Keep(now with { StatsApiPreviousRate = previous })) return (StatsApiSetupResult.NotSaved, now);
                // It is not known if the game falls back to its default port when the key is missing.
                if (Find(text, PortKey) is not { Success: true }) changed = With(changed, PortKey, $"{DefaultPort}");
                changed = With(changed, RateKey, OnRate);
            }
            else if (!needed)
            {
                if (rate == Rate(OnRate)) changed = With(text, RateKey, previous!); // another rate is the player's own
                previous = null;
            }
            if (changed != text) Write(changed);
            wanted = wanted with { StatsApiPreviousRate = previous };
            if (Keep(wanted)) return (StatsApiSetupResult.Ok, wanted);

            // The choice is not saved, so the file goes back too.
            try
            {
                if (!existed) File.Delete(file);
                else if (changed != text) Write(text);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (StatsApiSetupResult.NotSaved, saved); } // they know the old rate
            Keep(now);
            return (StatsApiSetupResult.NotSaved, now);

            void Write(string content)
            {
                // The move would replace a read-only file on some systems.
                if (File.Exists(file) && File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)) throw new UnauthorizedAccessException();
                AtomicFile.Write(file, [.. bom, .. encoding.GetBytes(content)]);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Failed(StatsApiSetupResult.Locked); }

        bool Keep(Settings settings)
        {
            if (settings != saved && !save(settings)) return false;
            saved = settings;
            return true;
        }

        (StatsApiSetupResult, Settings) Failed(StatsApiSetupResult result)
        {
            if (!needed) return Keep(wanted) ? (result, wanted) : (StatsApiSetupResult.NotSaved, now);
            Keep(now); // takes back the note of the old rate
            return (result, now);
        }
    }

    /// <summary>The port the game listens on: the one in the file, else the game's default.</summary>
    public int Port
    {
        get
        {
            try
            {
                return int.TryParse(Value(Read().Text, PortKey), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                    && port is > 0 and <= ushort.MaxValue ? port : DefaultPort;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return DefaultPort; }
        }
    }

    /// <summary>True when the API is on in the file, but the file changed after the running game read it.</summary>
    public bool NeedsRestart(DateTime gameStarted)
    {
        try { return Rate(Value(Read().Text, RateKey)) > 0 && File.GetLastWriteTimeUtc(file) > gameStarted.ToUniversalTime(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The file as text that turns back into the same bytes; an <see cref="IOException"/> when it would not. A missing file is
    /// normal and reads as empty.</summary>
    (byte[] Bom, Encoding Encoding, string Text) Read()
    {
        if (!File.Exists(file)) return ([], Encoding.Latin1, "");
        var bytes = File.ReadAllBytes(file);
        // Latin1 maps every byte to one character and back, so UTF-8 and any Windows code page survive as they are.
        var (bom, encoding) = bytes switch
        {
            [0xFF, 0xFE, ..] => (2, Encoding.Unicode),
            [0xFE, 0xFF, ..] => (2, Encoding.BigEndianUnicode),
            [0xEF, 0xBB, 0xBF, ..] => (3, Encoding.Latin1),
            _ => (0, Encoding.Latin1),
        };
        var text = encoding.GetString(bytes, bom, bytes.Length - bom);
        // NUL: UTF-16 without its mark. Text we add would be in another encoding than the rest.
        if (text.Contains('\0') || !encoding.GetBytes(text).AsSpan().SequenceEqual(bytes.AsSpan(bom)))
            throw new IOException("The file's encoding cannot be kept.");
        return (bytes[..bom], encoding, text);
    }

    static double Rate(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate) ? rate : 0;

    static string? Value(string text, string key) => Find(text, key) is { Success: true } line ? line.Groups[1].Value.TrimEnd() : null;

    /// <summary>The key's value in our section (group 1, up to a comment or the end of the line).</summary>
    static Match? Find(string text, string key)
    {
        if (Header(text) is not { Success: true } header) return null;
        var from = header.Index + header.Length;
        var next = Regex.Match(text[from..], @"^[ \t]*\[", RegexOptions.Multiline);
        var to = next.Success ? from + next.Index : text.Length;
        return new Regex($@"^[ \t]*{key}[ \t]*=[ \t]*([^\r\n;]*)", Options).Match(text, from, to - from);
    }

    static Match Header(string text) => Regex.Match(text, $@"^[ \t]*{Regex.Escape(Section)}[^\r\n]*", Options);

    const RegexOptions Options = RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    static string With(string text, string key, string to)
    {
        if (Find(text, key) is { Success: true } line)
        {
            var value = line.Groups[1];
            return text[..value.Index] + to + text[(value.Index + value.Value.TrimEnd().Length)..];
        }
        var newLine = text.Contains('\n') && !text.Contains("\r\n") ? "\n" : "\r\n"; // the file's own; Windows' for a new one
        if (Header(text) is { Success: true } header)
            return text.Insert(header.Index + header.Length, $"{newLine}{key}={to}");
        var gap = text.Length == 0 || text.EndsWith('\n') ? "" : newLine;
        return $"{text}{gap}{Section}{newLine}{key}={to}{newLine}";
    }
}
