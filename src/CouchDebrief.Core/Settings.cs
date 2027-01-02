using System.Text.Json;
using System.Text.Json.Serialization;

namespace CouchDebrief.Core;

/// <remarks>
/// A property with a default other than the type's own uses <c>set</c>, not <c>init</c>: the compile-time JSON reader
/// (Native AOT) fills a missing init-only property with the type's default, so an older file would lose these defaults.
/// </remarks>
public sealed record Settings
{
    /// <summary>
    /// The coach is always "&lt;first name&gt; Debrief"; the user only picks the first name. Empty (the default) means the
    /// picked coach's own name (<see cref="Coaches.Of"/>), so a file without a name follows its coach.
    /// </summary>
    public string CoachFirstName { get; set; } = "";
    public string? ReplayFolderOverride { get; init; }
    public bool StartWithWindows { get; set; } = true;
    /// <summary>The player answered "Start with Windows?" (or the file predates the question: those already had it on). A first run
    /// starts with it off and asks once on the dashboard.</summary>
    public bool StartupAsked { get; set; } = true;
    /// <summary>The one-time "still here, in the tray" note was shown after the first close.</summary>
    public bool TrayHintShown { get; set; }
    /// <summary>The coached player's key (<c>PlayerIdentity.Key</c>: an online id such as a SteamID64, or "epic:…" for OnlineID-0 players), found from the replays on first use.</summary>
    public string? PlayerId { get; init; }
    /// <summary>The coached player's in-game name, so Settings can show it before any replay is read.</summary>
    public string? PlayerName { get; init; }
    /// <summary>True once the player picked themselves under "That's not me"; detection never overrides that.</summary>
    public bool PlayerPicked { get; init; }
    /// <summary>Who detection found, kept apart from a pick so Settings can still tag them "Found automatically".</summary>
    public string? DetectedPlayerId { get; init; }
    /// <summary>The detected player: the saved one, or the coached one when nobody picked by hand.</summary>
    [JsonIgnore] public string? Detected => DetectedPlayerId ?? (PlayerPicked ? null : PlayerId);

    /// <summary>Any OpenAI-compatible chat completions endpoint (OpenRouter, Anthropic compat, Ollama, LM Studio...).</summary>
    public string AiBaseUrl { get; set; } = "https://openrouter.ai/api/v1";
    public string AiModel { get; set; } = "";
    /// <summary>API key encrypted for the current Windows user (DPAPI), base64. Never stored in plain text.</summary>
    public string? AiKeyProtected { get; init; }
    /// <summary>The coach talks through the player's GitHub Copilot plan instead of the endpoint above, which stays saved for switching back.</summary>
    public bool UseCopilot { get; init; }
    /// <summary>The GitHub user token from the device flow (with its refresh token and expiry, as JSON), encrypted exactly like <see cref="AiKeyProtected"/>.</summary>
    public string? CopilotTokenProtected { get; init; }
    /// <summary>The signed-in GitHub login, so Settings can show it without a network call.</summary>
    public string? CopilotLogin { get; init; }
    /// <summary>The player cancelled or removed the Copilot download: it never starts by itself again until they press Download.</summary>
    public bool CopilotDownloadDeclined { get; init; }
    /// <summary>The coach talks through the player's ChatGPT plan (Sign in with ChatGPT) instead of the endpoint above, which stays saved for switching back.</summary>
    public bool UseChatGpt { get; init; }
    /// <summary>The issued client id and the OAuth tokens (as JSON), encrypted exactly like <see cref="AiKeyProtected"/>.</summary>
    public string? ChatGptTokenProtected { get; init; }
    /// <summary>The signed-in ChatGPT account's email, from the ID token, so Settings can show it without a network call.</summary>
    public string? ChatGptEmail { get; init; }
    /// <summary>The granted scopes include chatgpt.tokens.use.direct: the plan may pay for takes.</summary>
    public bool ChatGptPlanUsage { get; init; }
    /// <summary>Which of the six coaches: the look, the voice, the default first name and the pronouns, never the numbers.</summary>
    public CoachId Coach { get; init; }
    /// <summary>The player's own pronouns, for the coach's words.</summary>
    public PlayerPronouns PlayerPronouns { get; init; }

    /// <summary>The main window stays one column, also where there is room for the conversation and the dashboard side by side.</summary>
    public bool OneColumn { get; init; }

    /// <summary>The coach speaks up on the score screen when no replay was saved.</summary>
    public bool SaveReminder { get; init; }
    /// <summary>The reminder also plays a short sound.</summary>
    public bool ReminderSound { get; set; } = true;
    /// <summary>How loud, 10 to 100: off is <see cref="ReminderSound"/>'s job.</summary>
    [JsonConverter(typeof(VolumeConverter))]
    public int ReminderVolume { get; set => field = Math.Clamp(value, 10, 100); } = 70;
    /// <summary>The one-time offer on the dashboard was answered, or the switch in Settings was used.</summary>
    public bool SaveReminderAsked { get; init; }
    /// <summary>The player let the app turn on the game's live events for "Show me". Off, Show me still works while the reminder keeps them on.</summary>
    public bool ShowMe { get; init; }

    /// <summary>The rate Rocket League's Stats API had before the app turned it on, to put back later. Null: the app did not turn it on.</summary>
    public string? StatsApiPreviousRate { get; init; }

    public string CoachName => $"{CoachFirst} Debrief";
    public string CoachFirst => string.IsNullOrWhiteSpace(CoachFirstName) ? Coaches.Of(Coach).Name : CoachFirstName.Trim();
    [JsonIgnore] public Pronouns CoachPronouns => Coaches.Of(Coach).Pronouns;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CouchDebrief", "settings.json");

    public static Settings Load(string? path = null)
    {
        path ??= DefaultPath;
        try { return File.Exists(path) ? Read(File.ReadAllText(path)) : FirstRun; }
        catch (JsonException) { return new(); } // shortcut: a corrupt file resets settings, add a backup once there's more in here
        // Held by an antivirus or a sync tool: defaults for this run, the file itself is left as it is.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new() { Unread = true }; }
    }

    static Settings Read(string json)
    {
        if (JsonSerializer.Deserialize(json, CoreJson.Default.Settings) is not { } s) return new();
        // A file from before the six coaches has a tone instead: the coach who talks like it takes over, and a default name goes.
        using var file = JsonDocument.Parse(json);
        if (file.RootElement.TryGetProperty(nameof(Coach), out _)) return s;
        var tone = file.RootElement.TryGetProperty("CoachTone", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()!.ToLowerInvariant() : "";
        // Only the names of that version: a Jason or a Vanessa in an old file was typed by the player and stays.
        var untyped = string.IsNullOrWhiteSpace(s.CoachFirstName) || s.CoachFirstName.Trim().ToLowerInvariant() is "john" or "jane" or "jules";
        return s with
        {
            Coach = tone switch { "gentle" => CoachId.Marzipan, "savage" => CoachId.Tm8, _ => CoachId.John },
            CoachFirstName = untyped ? "" : s.CoachFirstName,
        };
    }

    /// <summary>No settings file yet: nothing is written to the Run key until the player says yes to starting with Windows.</summary>
    public static Settings FirstRun => new() { StartWithWindows = false, StartupAsked = false };

    /// <summary>The file was there but could not be read (held, no access): this run never saves over it, so a key and sign-ins
    /// it holds survive. Carried along by <c>with</c>.</summary>
    [JsonIgnore] public bool Unread { get; init; }

    /// <summary>Writes the settings whole or not at all. False when the file can't be written (held, read-only, or it
    /// could not be read at start): the
    /// settings still apply for this run.</summary>
    public bool Save(string? path = null)
    {
        if (Unread) return false;
        try { AtomicFile.Write(path ?? DefaultPath, JsonSerializer.Serialize(this, CoreJson.Default.Settings)); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>
/// Stores an enum as its name; anything it does not know (a newer value, a number, null) reads as the fallback instead of
/// failing the whole file.
/// </summary>
abstract class WordConverter<T>(T fallback) : JsonConverter<T> where T : struct, Enum
{
    public override bool HandleNull => true;

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var word = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        reader.Skip(); // steps over an object or array; no-op on a single value
        // Names only: Enum.TryParse would also take "7" or "-1".
        return Enum.GetValues<T>().Where(t => t.ToString().Equals(word, StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(fallback).First();
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

/// <summary>A volume that is not a whole number is rounded, and one that is no number reads as the default, instead of failing the whole file.</summary>
sealed class VolumeConverter : JsonConverter<int>
{
    public override bool HandleNull => true;

    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var volume)) return (int)Math.Clamp(Math.Round(volume), 10, 100);
        reader.Skip();
        return new Settings().ReminderVolume;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}

sealed class CoachConverter() : WordConverter<CoachId>(CoachId.John);
sealed class PronounsConverter() : WordConverter<PlayerPronouns>(PlayerPronouns.NotSet);
