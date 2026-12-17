using System.Text.Json;

namespace CouchDebrief.Core;

public sealed record Settings
{
    /// <summary>The coach is always "&lt;first name&gt; Debrief"; the user only picks the first name.</summary>
    public string CoachFirstName { get; init; } = "John";
    public string? ReplayFolderOverride { get; init; }
    public bool StartWithWindows { get; init; } = true;
    /// <summary>The coached player's online id (e.g. SteamID64), found from the replays on first use.</summary>
    public string? PlayerId { get; init; }

    /// <summary>Any OpenAI-compatible chat completions endpoint (OpenRouter, Anthropic compat, Ollama, LM Studio...).</summary>
    public string AiBaseUrl { get; init; } = "https://openrouter.ai/api/v1";
    public string AiModel { get; init; } = "";
    /// <summary>API key encrypted for the current Windows user (DPAPI), base64. Never stored in plain text.</summary>
    public string? AiKeyProtected { get; init; }

    public string CoachName => $"{CoachFirst} Debrief";
    public string CoachFirst => string.IsNullOrWhiteSpace(CoachFirstName) ? "John" : CoachFirstName.Trim();

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CouchDebrief", "settings.json");

    public static Settings Load(string? path = null)
    {
        path ??= DefaultPath;
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new() : new(); }
        catch (JsonException) { return new(); } // shortcut: a corrupt file resets settings, add a backup once there's more in here
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }
}
