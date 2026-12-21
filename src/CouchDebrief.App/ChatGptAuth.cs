using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App;

[JsonSerializable(typeof(ChatGptToken))]
partial class ChatGptJson : JsonSerializerContext; // compile-time JSON for Native AOT

/// <summary>
/// A Sign in with ChatGPT connection: the client id OpenAI issued to this app for the account, the account's <c>sub</c>, and the
/// OAuth tokens with their granted scopes. Saved as JSON, encrypted with <see cref="ApiKeyProtector"/> like the API key.
/// </summary>
public sealed record ChatGptToken(string ClientId, string Subject, string Access, string? Refresh, DateTimeOffset Expires, string Scope)
{
    /// <summary>The scope that lets the player's plan pay for calls. A valid sign-in without it may not use the plan.</summary>
    public const string PlanScope = "chatgpt.tokens.use.direct";

    public bool PlanUsage => Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(PlanScope);

    /// <summary>Refreshed when less than a minute is left (OpenAI's access tokens last an hour).</summary>
    public bool NeedsRefresh(DateTimeOffset now) => Expires - now < TimeSpan.FromMinutes(1);

    public string ToJson() => JsonSerializer.Serialize(this, ChatGptJson.Default.ChatGptToken);

    /// <summary>The saved connection, or null when there is none or it doesn't read.</summary>
    public static ChatGptToken? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonSerializer.Deserialize(json, ChatGptJson.Default.ChatGptToken) is { Access.Length: > 0, ClientId.Length: > 0 } t ? t : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Never the tokens: a record would print them in any log or exception message.</summary>
    public override string ToString() => $"ChatGptToken {{ ClientId = {ClientId}, Expires = {Expires:O}, Scope = {Scope} }}";
}

/// <summary>
/// Sign in with ChatGPT for an open-source local app, as OpenAI's devkit does it (github.com/openai/sign-in-with-chatgpt-devkit,
/// packages/local/src/oauth.ts): a loopback listener on 127.0.0.1, the system browser at auth.openai.com with PKCE S256, state and
/// nonce, dynamic client registration on the first sign-in, the code exchange, and the ID token checked against OpenAI's keys.
/// Only auth.openai.com is called. Tokens never leave this class but in the returned <see cref="ChatGptToken"/>.
/// </summary>
public sealed class ChatGptAuth(HttpClient http, int port = 1455, Func<DateTimeOffset>? clock = null)
{
    public const string Issuer = "https://auth.openai.com";
    public const string Resource = "https://api.openai.com/v1";
    const string Scopes = "openid profile email offline_access resource.invoke " + ChatGptToken.PlanScope;
    const string CallbackPath = "/auth/callback";
    /// <summary>What the first sign-in asks for; OpenAI hands back the client id it registers for this app and account.</summary>
    const string DynamicClient = "dynamic_agent_client";

    readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);

    /// <summary>
    /// Opens the browser (through <paramref name="openBrowser"/>) and waits for the player to finish on ChatGPT. <paramref name="previous"/>
    /// reuses its issued client id and must come back as the same account; <paramref name="consent"/> asks again for every permission
    /// (turning plan usage on). Returns the connection and the account's email. Throws <see cref="ChatGptSignInException"/>
    /// (Cancelled, Failed) or <see cref="HttpRequestException"/> offline. Cancelling <paramref name="ct"/> closes the listener.
    /// </summary>
    public async Task<(ChatGptToken Token, string Email)> SignInAsync(ChatGptToken? previous, string? email, bool consent,
        Action<string> openBrowser, CancellationToken ct)
    {
        var oidc = await DiscoverAsync(ct);
        string state = Random(), nonce = Random(), verifier = Random();
        var listener = Listen(port);
        try
        {
            var redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}{CallbackPath}";
            var query = new Dictionary<string, string>
            {
                ["client_id"] = previous?.ClientId ?? DynamicClient,
                ["response_type"] = "code",
                ["redirect_uri"] = redirect,
                ["scope"] = Scopes,
                ["resource"] = Resource,
                ["state"] = state,
                ["nonce"] = nonce,
                ["code_challenge_method"] = "S256",
                ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            };
            if (previous is null) query["agent_name_hint"] = "Couch Debrief";
            if (previous is not null && !string.IsNullOrEmpty(email)) query["login_hint"] = email;
            if (consent) query["prompt"] = "consent";
            var callback = AwaitCallbackAsync(listener, state, previous?.ClientId, ct);
            openBrowser($"{oidc.Authorize}?{string.Join('&', query.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"))}");
            var (code, clientId) = await callback;

            using var reply = await PostAsync(oidc.Token, new()
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = clientId,
                ["code"] = code,
                ["code_verifier"] = verifier,
                ["redirect_uri"] = redirect,
                ["resource"] = Resource,
            }, ct) ?? throw Failed();
            var r = reply.RootElement;
            if (Text(r, "id_token") is not { } idToken) throw Failed();
            var (subject, mail) = await VerifyAsync(oidc, idToken, clientId, nonce, ct);
            if (previous is not null && subject != previous.Subject) throw Failed(); // a different account than the one saved
            return (Tokens(r, clientId, subject, requireRefresh: false, scope: null), mail ?? "your ChatGPT account");
        }
        finally { listener.Stop(); }
    }

    /// <summary>A new token pair for the saved connection; the old refresh token stops working. Throws
    /// <see cref="ChatGptSignInException"/> (SignedOut) when OpenAI won't refresh it, so the player signs in again;
    /// <see cref="HttpRequestException"/> offline or when OpenAI is down; <see cref="ChatGptCoach.ApiException"/> (429) when it asks to
    /// wait, with the saved tokens still good.</summary>
    public async Task<ChatGptToken> RefreshAsync(ChatGptToken token, CancellationToken ct)
    {
        if (token.Refresh is null) throw new ChatGptSignInException(ChatGptState.SignedOut);
        var oidc = await DiscoverAsync(ct);
        // shortcut: a refresh is not checkpointed before the ID token check, so a crash in between signs the player out; fine for one
        // take an hour, add the devkit's pendingRefresh if it ever bites.
        using var reply = await PostAsync(oidc.Token, new()
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = token.ClientId,
            ["refresh_token"] = token.Refresh,
            ["resource"] = Resource,
        }, ct) ?? throw new ChatGptSignInException(ChatGptState.SignedOut);
        var r = reply.RootElement;
        try
        {
            // OAuth may leave the scope out of a refresh when it is unchanged.
            var fresh = Tokens(r, token.ClientId, token.Subject, requireRefresh: true, scope: Text(r, "scope") ?? token.Scope);
            if (Text(r, "id_token") is { } idToken && (await VerifyAsync(oidc, idToken, token.ClientId, null, ct)).Subject != token.Subject) throw Failed();
            return fresh;
        }
        catch (ChatGptSignInException) { throw new ChatGptSignInException(ChatGptState.SignedOut); }
    }

    // ---- the loopback callback ----

    /// <summary>127.0.0.1 only, never localhost. 1455 when free, else any free port (only the port may vary between sign-ins).</summary>
    static TcpListener Listen(int port)
    {
        foreach (var p in new[] { port, 0 }.Distinct())
        {
            var listener = new TcpListener(IPAddress.Loopback, p);
            try { listener.Start(); return listener; }
            catch (SocketException) when (p != 0) { listener.Dispose(); }
        }
        throw new InvalidOperationException("unreachable");
    }

    /// <summary>
    /// Serves the browser's redirect to /auth/callback and returns its code with the client id to exchange it under. Requests that
    /// aren't the callback, or carry another state (a stray tab, a preconnect), get an error page and leave the sign-in waiting.
    /// </summary>
    static async Task<(string Code, string ClientId)> AwaitCallbackAsync(TcpListener listener, string state, string? savedClientId, CancellationToken ct)
    {
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var done = new TaskCompletionSource<(string, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var cancel = ct.Register(() => done.TrySetCanceled(ct));
        _ = Task.Run(AcceptAsync); // off the UI thread: the sockets never need it
        return await done.Task;

        async Task AcceptAsync()
        {
            try
            {
                while (!done.Task.IsCompleted) _ = ServeAsync(await listener.AcceptTcpClientAsync(ct));
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { } // stopped
        }

        async Task ServeAsync(TcpClient client)
        {
            using var connection = client;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                var stream = client.GetStream();
                var head = await ReadHeadAsync(stream, timeout.Token);
                var lines = head.Split("\r\n");
                var parts = lines[0].Split(' ');
                var host = lines.Skip(1).FirstOrDefault(l => l.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))?[5..].Trim();
                var target = parts.Length == 3 ? parts[1] : "";
                var path = target.Split('?')[0];
                if (parts[0] != "GET" || host != $"127.0.0.1:{port}" || path != CallbackPath || done.Task.IsCompleted)
                {
                    await RespondAsync(stream, "404 Not Found", "Not found", timeout.Token);
                    return;
                }
                var q = System.Web.HttpUtility.ParseQueryString(target.Contains('?') ? target[(target.IndexOf('?') + 1)..] : "");
                if (q.GetValues("state") is not [var returned]
                    || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(returned), Encoding.UTF8.GetBytes(state)))
                {
                    await RespondAsync(stream, "400 Bad Request", "Return to the browser tab that started the sign-in.", timeout.Token);
                    return;
                }
                var returnedClient = q.GetValues("client_id");
                var clientId = returnedClient?.FirstOrDefault() ?? savedClientId;
                // A new registration that names no issued id is incomplete; a saved one must come back unchanged.
                Exception? failed = q["error"] is { } error ? new ChatGptSignInException(error == "access_denied" ? ChatGptState.Cancelled : ChatGptState.Failed)
                    : q.GetValues("code") is not [_] || returnedClient is { Length: > 1 } || clientId is null or DynamicClient
                      || clientId.Length > 200 || !clientId.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
                      || savedClientId is not null && returnedClient is not null && savedClientId != clientId ? Failed() : null;
                await RespondAsync(stream, "200 OK", failed is null ? "You're signed in. Head back to Couch Debrief; you can close this tab."
                    : "The sign-in didn't finish. Head back to Couch Debrief to try again.", timeout.Token);
                if (failed is not null) done.TrySetException(failed);
                else done.TrySetResult((q["code"]!, clientId!));
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException) { } // a connection that never asked
        }
    }

    static async Task<string> ReadHeadAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), ct);
            if (n == 0) break;
            read += n;
            if (Encoding.ASCII.GetString(buffer, 0, read).Contains("\r\n\r\n")) break;
        }
        return Encoding.ASCII.GetString(buffer, 0, read);
    }

    static async Task RespondAsync(NetworkStream stream, string status, string message, CancellationToken ct)
    {
        var html = $"<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><title>Couch Debrief</title>"
                   + $"<body style=\"font:17px system-ui;max-width:32rem;margin:18vh auto;padding:24px\"><p>{WebUtility.HtmlEncode(message)}</p></body></html>";
        var body = Encoding.UTF8.GetBytes(html);
        var head = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\n"
                   + "Referrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
        await stream.WriteAsync(body, ct);
    }

    // ---- auth.openai.com ----

    sealed record Oidc(string Authorize, string Token, string Jwks);

    /// <summary>OpenAI's endpoints and signing keys, from its OpenID configuration; each must live on auth.openai.com.</summary>
    async Task<Oidc> DiscoverAsync(CancellationToken ct)
    {
        using var response = await http.GetAsync($"{Issuer}/.well-known/openid-configuration", ct);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"OpenID configuration: {(int)response.StatusCode}");
        using var doc = await ParseAsync(response, ct) ?? throw Failed();
        var r = doc.RootElement;
        string Endpoint(string name) => Text(r, name) is { } url && Uri.TryCreate(url, UriKind.Absolute, out var u)
            && u.GetLeftPart(UriPartial.Authority) == Issuer ? url : throw Failed();
        if (Text(r, "issuer") != Issuer) throw Failed();
        return new Oidc(Endpoint("authorization_endpoint"), Endpoint("token_endpoint"), Endpoint("jwks_uri"));
    }

    /// <summary>The token endpoint's JSON on success; null when OpenAI refused (its error code is not needed: every refusal means
    /// signing in again). Throws <see cref="HttpRequestException"/> offline or on a server error, <see cref="ChatGptCoach.ApiException"/>
    /// (429) when OpenAI asks to wait.</summary>
    async Task<JsonDocument?> PostAsync(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await http.SendAsync(request, ct);
        if ((int)response.StatusCode >= 500) throw new HttpRequestException($"token endpoint: {(int)response.StatusCode}");
        // Too many requests is not a refusal: the tokens still work later, so this must not read as signed out.
        if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new ChatGptCoach.ApiException(429, null, CoachClient.RetryAfter(response));
        return response.IsSuccessStatusCode ? await ParseAsync(response, ct) : null;
    }

    static async Task<JsonDocument?> ParseAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try { return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct)) is { RootElement.ValueKind: JsonValueKind.Object } d ? d : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>The tokens from a token response, as the devkit checks them: a bearer access token with its lifetime, the granted
    /// scope, and a refresh token whenever offline_access was granted.</summary>
    ChatGptToken Tokens(JsonElement r, string clientId, string subject, bool requireRefresh, string? scope)
    {
        scope ??= Text(r, "scope") ?? throw Failed();
        var refresh = Text(r, "refresh_token");
        if (Text(r, "access_token") is not { } access || !string.Equals(Text(r, "token_type"), "bearer", StringComparison.OrdinalIgnoreCase)
            || !r.TryGetProperty("expires_in", out var e) || !e.TryGetDouble(out var seconds) || seconds <= 0
            || refresh is null && (requireRefresh || scope.Split(' ').Contains("offline_access")))
            throw Failed();
        return new ChatGptToken(clientId, subject, access, refresh, _clock() + TimeSpan.FromSeconds(seconds), scope);
    }

    /// <summary>Checks the ID token's RS256 signature against OpenAI's published keys and its claims (issuer, audience = the issued
    /// client id, expiry, nonce); returns <c>sub</c>, the identity, and the email to show.</summary>
    async Task<(string Subject, string? Email)> VerifyAsync(Oidc oidc, string idToken, string clientId, string? nonce, CancellationToken ct)
    {
        try
        {
            var parts = idToken.Split('.');
            if (parts.Length != 3) throw Failed();
            using var header = JsonDocument.Parse(FromBase64Url(parts[0]));
            using var payload = JsonDocument.Parse(FromBase64Url(parts[1]));
            if (Text(header.RootElement, "alg") != "RS256") throw Failed();
            var kid = Text(header.RootElement, "kid");

            using var keys = await http.GetAsync(oidc.Jwks, ct);
            if (!keys.IsSuccessStatusCode) throw new HttpRequestException($"signing keys: {(int)keys.StatusCode}");
            using var jwks = await ParseAsync(keys, ct) ?? throw Failed();
            var key = jwks.RootElement.GetProperty("keys").EnumerateArray()
                .FirstOrDefault(k => Text(k, "kty") == "RSA" && (kid is null || Text(k, "kid") == kid));
            if (key.ValueKind != JsonValueKind.Object) throw Failed();
            if (Text(key, "n") is not { } n || Text(key, "e") is not { } exponent) throw Failed();
            using var rsa = RSA.Create(new RSAParameters { Modulus = FromBase64Url(n), Exponent = FromBase64Url(exponent) });
            if (!rsa.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), FromBase64Url(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                throw Failed();

            var c = payload.RootElement;
            var now = _clock();
            string[] audience = c.TryGetProperty("aud", out var aud)
                ? aud.ValueKind == JsonValueKind.Array ? [.. aud.EnumerateArray().Select(a => a.GetString() ?? "")] : [aud.GetString() ?? ""]
                : [];
            var azp = Text(c, "azp");
            if (Text(c, "iss") != Issuer || !audience.Contains(clientId) || azp is not null && azp != clientId || audience.Length > 1 && azp != clientId
                || !c.TryGetProperty("exp", out var exp) || DateTimeOffset.FromUnixTimeSeconds(exp.GetInt64()) < now - TimeSpan.FromSeconds(5)
                || !c.TryGetProperty("iat", out _) || Text(c, "sub") is not { } sub || nonce is not null && Text(c, "nonce") != nonce)
                throw Failed();
            return (sub, Text(c, "email"));
        }
        catch (Exception e) when (e is JsonException or FormatException or KeyNotFoundException or InvalidOperationException or CryptographicException)
        {
            throw Failed();
        }
    }

    static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    static ChatGptSignInException Failed() => new(ChatGptState.Failed);

    static string Random() => Base64Url(RandomNumberGenerator.GetBytes(32));

    internal static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static byte[] FromBase64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
