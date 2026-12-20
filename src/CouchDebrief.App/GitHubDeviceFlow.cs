using System.Net.Http;
using System.Text.Json;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App;

[System.Text.Json.Serialization.JsonSerializable(typeof(CopilotToken))]
partial class TokenJson : System.Text.Json.Serialization.JsonSerializerContext; // compile-time JSON for Native AOT

/// <summary>
/// A GitHub user token from the device flow. With "expire user authorization tokens" on, GitHub also hands out a refresh
/// token and the access token lasts 8 hours; otherwise <see cref="Refresh"/> and <see cref="Expires"/> are null and it lasts until revoked.
/// Saved as JSON, encrypted with <see cref="ApiKeyProtector"/> like the API key.
/// </summary>
public sealed record CopilotToken(string Access, string? Refresh = null, DateTimeOffset? Expires = null)
{
    public string ToJson() => JsonSerializer.Serialize(this, TokenJson.Default.CopilotToken);

    /// <summary>The saved token, or null when there is none or it doesn't read.</summary>
    public static CopilotToken? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonSerializer.Deserialize(json, TokenJson.Default.CopilotToken) is { Access.Length: > 0 } t ? t : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Refresh before a call when less than this is left: the Copilot runtime wants more than an hour.</summary>
    public static readonly TimeSpan RefreshWithin = TimeSpan.FromMinutes(70);

    public bool NeedsRefresh(DateTimeOffset now) => Refresh is not null && Expires is { } at && at - now < RefreshWithin;
}

/// <summary>
/// GitHub's device flow for our GitHub App (no client secret): ask for a code, poll until the player approves it at
/// github.com/login/device, and refresh the token later. Only github.com/login/device/code and
/// github.com/login/oauth/access_token are called.
/// </summary>
public sealed class GitHubDeviceFlow(HttpClient http, Func<TimeSpan, CancellationToken, Task>? wait = null, Func<DateTimeOffset>? clock = null)
{
    /// <summary>The Couch Debrief GitHub App. Public: the device flow has no secret.</summary>
    public const string ClientId = "Iv23liNvF1ARr9mxm6Kn";
    const string CodeUrl = "https://github.com/login/device/code";
    const string TokenUrl = "https://github.com/login/oauth/access_token";

    readonly Func<TimeSpan, CancellationToken, Task> _wait = wait ?? Task.Delay;
    readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);

    /// <summary>Asks GitHub for a code to show the player. Throws <see cref="HttpRequestException"/> offline.</summary>
    public async Task<DeviceCode> RequestCodeAsync(CancellationToken ct)
    {
        using var reply = await PostAsync(CodeUrl, new() { ["client_id"] = ClientId }, ct);
        var r = reply.RootElement;
        if (!r.TryGetProperty("device_code", out var device)) throw Failed();
        return new DeviceCode(r.GetProperty("user_code").GetString()!, r.GetProperty("verification_uri").GetString()!,
            TimeSpan.FromSeconds(r.GetProperty("expires_in").GetInt32()), device.GetString()!,
            TimeSpan.FromSeconds(r.TryGetProperty("interval", out var i) ? i.GetInt32() : 5));
    }

    /// <summary>
    /// Polls until the player approves the code. Throws <see cref="CopilotSignInException"/>: Expired (the code ran out,
    /// also counted from its expires_in), Denied (cancelled on GitHub) or Failed (anything else GitHub says no to).
    /// </summary>
    public async Task<CopilotToken> AwaitApprovalAsync(DeviceCode code, CancellationToken ct)
    {
        var interval = code.Interval;
        var waited = TimeSpan.Zero;
        while (true)
        {
            if (waited >= code.ExpiresIn) throw new CopilotSignInException(CopilotState.Expired);
            await _wait(interval, ct);
            waited += interval;
            using var reply = await PostAsync(TokenUrl, new()
            {
                ["client_id"] = ClientId,
                ["device_code"] = code.Device,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            }, ct);
            var r = reply.RootElement;
            switch (Error(r))
            {
                case null: return Token(r);
                case "authorization_pending": break;
                case "slow_down": interval += TimeSpan.FromSeconds(5); break;
                case "expired_token": throw new CopilotSignInException(CopilotState.Expired);
                case "access_denied": throw new CopilotSignInException(CopilotState.Denied);
                default: throw Failed();
            }
        }
    }

    /// <summary>A new token pair from the refresh token, without a client secret (allowed for device-flow tokens). The old pair stops working.
    /// Throws <see cref="CopilotSignInException"/> (SignedOut) when GitHub won't refresh it, so the player signs in again.</summary>
    public async Task<CopilotToken> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        using var reply = await PostAsync(TokenUrl, new()
        {
            ["client_id"] = ClientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
        }, ct);
        return Error(reply.RootElement) is null ? Token(reply.RootElement) : throw new CopilotSignInException(CopilotState.SignedOut);
    }

    async Task<JsonDocument> PostAsync(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await http.SendAsync(request, ct);
        // GitHub answers the device flow's errors with 200 and an "error" field; anything else that isn't JSON is a failure.
        var body = await response.Content.ReadAsStringAsync(ct);
        try { return JsonDocument.Parse(body); }
        catch (JsonException) { throw new CopilotSignInException(CopilotState.Failed); }
    }

    static string? Error(JsonElement r) => r.ValueKind == JsonValueKind.Object && r.TryGetProperty("error", out var e) ? e.GetString() : null;

    static CopilotSignInException Failed() => new(CopilotState.Failed);

    CopilotToken Token(JsonElement r)
    {
        if (!r.TryGetProperty("access_token", out var access) || access.GetString() is not { Length: > 0 } token) throw Failed();
        var refresh = r.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null;
        DateTimeOffset? expires = r.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? _clock() + TimeSpan.FromSeconds(s) : null;
        return new CopilotToken(token, refresh, expires);
    }
}
