namespace CouchDebrief.App.ViewModels;

/// <summary>
/// Where the AI key comes from. Picking a named one fills the endpoint and a default model; Custom keeps whatever is typed.
/// Endpoints, models, key pages and request profiles checked against each provider's docs on 2026-12-18
/// (sources in the issue #24 prototype brief, not kept in the repo); the request profiles are not verified with live keys.
/// </summary>
/// <param name="TokenField">The reply budget's field: OpenAI's reasoning models want max_completion_tokens.</param>
/// <param name="MaxTokens">The reply budget. Thinking counts against it on the named providers, so theirs is roomy; the prompt keeps the take short.
/// An answer to a question gets at least <see cref="CoachClient"/>'s own minimum.</param>
/// <param name="Temperature">Whether to send temperature 0.8: Claude 4.7+ rejects it below 1, OpenAI's reasoning models may reject it.</param>
/// <param name="Effort">reasoning_effort to send, or null to send none (Anthropic's layer ignores it).</param>
public sealed record AiProvider(string Name, string BaseUrl, string Model, string KeyPage, string KeyLink,
    string TokenField = "max_tokens", int MaxTokens = 120, bool Temperature = true, string? Effort = null)
{
    public static readonly AiProvider OpenAi = new("OpenAI", "https://api.openai.com/v1", "gpt-6-luna",
        "https://platform.openai.com/api-keys", "Get an OpenAI key", "max_completion_tokens", 1024, Temperature: false, Effort: "none");
    public static readonly AiProvider Anthropic = new("Anthropic", "https://api.anthropic.com/v1", "claude-haiku-5-5",
        "https://platform.claude.com/keys/api-keys", "Get a Claude key", MaxTokens: 1024, Temperature: false);
    public static readonly AiProvider Gemini = new("Gemini", "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-3.5-flash-lite",
        "https://aistudio.google.com/apikey", "Get a free AI Studio key", MaxTokens: 1024, Effort: "low");
    /// <summary>Any other endpoint (OpenRouter, Ollama, LM Studio): today's exact request.</summary>
    public static readonly AiProvider Custom = new("Custom", "", "", "", "");

    /// <summary>The player's GitHub Copilot plan, through the Copilot SDK: no endpoint, key or model to type. Never returned by FromUrl or FromKey.</summary>
    public static readonly AiProvider Copilot = new("GitHub Copilot", "", "auto", "", "");

    /// <summary>The player's ChatGPT plan, through Sign in with ChatGPT and the Responses API: no endpoint, key or model to type. Never returned by FromUrl or FromKey.</summary>
    public static readonly AiProvider ChatGpt = new("ChatGPT", "", "", "", "");

    static readonly AiProvider[] Named = [OpenAi, Anthropic, Gemini];

    public const string OpenRouterUrl = "https://openrouter.ai/api/v1";

    public bool IsCustom => this == Custom;
    public bool IsCopilot => this == Copilot;
    public bool IsChatGpt => this == ChatGpt;
    /// <summary>Signs in to a plan instead of taking a key: no endpoint, key or model fields.</summary>
    public bool IsPlan => IsCopilot || IsChatGpt;

    /// <summary>The reasoning_effort for this model: Gemini Flash-Lite already thinks minimally, and Gemini 3.8 Flash rejects "minimal".</summary>
    public string? EffortFor(string model) =>
        this == Gemini && model.Contains("flash-lite", StringComparison.OrdinalIgnoreCase) ? null : Effort;

    /// <summary>The named provider whose endpoint this is, else Custom.</summary>
    public static AiProvider FromUrl(string? url)
    {
        var u = (url ?? "").Trim().TrimEnd('/');
        return Named.FirstOrDefault(p => string.Equals(p.BaseUrl, u, StringComparison.OrdinalIgnoreCase)) ?? Custom;
    }

    /// <summary>Whose key this looks like, from its prefix; null when it can't tell. A hint only: never blocks a key.</summary>
    public static AiProvider? FromKey(string? key)
    {
        var k = (key ?? "").Trim();
        if (k.StartsWith("sk-ant-", StringComparison.Ordinal)) return Anthropic;
        if (k.StartsWith("sk-or-", StringComparison.Ordinal)) return Custom; // OpenRouter
        if (k.StartsWith("AIza", StringComparison.Ordinal)) return Gemini;
        if (k.StartsWith("sk-", StringComparison.Ordinal)) return OpenAi;
        return null;
    }

    public override string ToString() => Name;
}
