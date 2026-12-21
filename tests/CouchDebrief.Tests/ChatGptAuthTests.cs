using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CouchDebrief.App;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.Tests;

/// <summary>
/// Sign in with ChatGPT end to end with a fake auth.openai.com (an HttpMessageHandler) and a fake browser that calls the real loopback
/// listener the way auth.openai.com's redirect would. No request reaches OpenAI.
/// </summary>
public class ChatGptAuthTests
{
    const string Issued = "oaiapp_test123";
    const string Sub = "user-sub-1";
    static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    static readonly RSA Key = RSA.Create(2048);

    /// <summary>auth.openai.com as the devkit sees it: discovery, signing keys and the token endpoint.</summary>
    sealed class FakeOpenAi : HttpMessageHandler
    {
        public readonly List<Dictionary<string, string>> TokenForms = [];
        public Func<Dictionary<string, string>, (HttpStatusCode, string)> Token = _ => (HttpStatusCode.OK, "{}");
        public bool Offline;
        public string? DropFromKey; // a published key missing "n" or "e"

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Offline) throw new HttpRequestException("No such host is known.");
            var url = request.RequestUri!.ToString();
            if (url == "https://auth.openai.com/.well-known/openid-configuration")
                return Json(HttpStatusCode.OK, """
                    {"issuer":"https://auth.openai.com","authorization_endpoint":"https://auth.openai.com/api/accounts/authorize",
                     "token_endpoint":"https://auth.openai.com/api/accounts/oauth/token","jwks_uri":"https://auth.openai.com/.well-known/jwks.json"}
                    """);
            if (url == "https://auth.openai.com/.well-known/jwks.json")
            {
                var p = Key.ExportParameters(false);
                var jwk = new JsonObject { ["kty"] = "RSA", ["kid"] = "k1", ["n"] = ChatGptAuth.Base64Url(p.Modulus!), ["e"] = ChatGptAuth.Base64Url(p.Exponent!) };
                if (DropFromKey is { } drop) jwk.Remove(drop);
                return Json(HttpStatusCode.OK, new JsonObject { ["keys"] = new JsonArray(jwk) }.ToJsonString());
            }
            if (url == "https://auth.openai.com/api/accounts/oauth/token")
            {
                var form = (await request.Content!.ReadAsStringAsync(ct)).Split('&')
                    .Select(kv => kv.Split('=')).ToDictionary(kv => kv[0], kv => Uri.UnescapeDataString(kv[1].Replace('+', ' ')));
                TokenForms.Add(form);
                var (status, body) = Token(form);
                return Json(status, body);
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    static string IdToken(string? nonce, string aud = Issued, string sub = Sub, RSA? signer = null, DateTimeOffset? exp = null)
    {
        static string Part(JsonObject o) => ChatGptAuth.Base64Url(Encoding.UTF8.GetBytes(o.ToJsonString()));
        var head = Part(new JsonObject { ["alg"] = "RS256", ["kid"] = "k1", ["typ"] = "JWT" });
        var claims = new JsonObject
        {
            ["iss"] = "https://auth.openai.com", ["aud"] = aud, ["sub"] = sub, ["email"] = "mika@example.com",
            ["exp"] = (exp ?? Now.AddHours(1)).ToUnixTimeSeconds(), ["iat"] = Now.ToUnixTimeSeconds(),
        };
        if (nonce is not null) claims["nonce"] = nonce;
        var body = Part(claims);
        var sig = (signer ?? Key).SignData(Encoding.ASCII.GetBytes($"{head}.{body}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{head}.{body}.{ChatGptAuth.Base64Url(sig)}";
    }

    static string Tokens(string? idToken, string scope = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct") =>
        new JsonObject
        {
            ["id_token"] = idToken, ["access_token"] = "at-1", ["refresh_token"] = "rt-1", ["token_type"] = "Bearer", ["expires_in"] = 3600, ["scope"] = scope,
        }.ToJsonString();

    /// <summary>The browser: reads the authorize URL, then calls the loopback redirect with what <paramref name="callback"/> adds.</summary>
    sealed class FakeBrowser(Func<Dictionary<string, string>, string> callback, Func<string, string[]>? strays = null)
    {
        public Dictionary<string, string> Query = [];
        public readonly List<HttpStatusCode> Answers = [];
        public string Nonce => Query["nonce"];

        public void Open(string url)
        {
            Assert.StartsWith("https://auth.openai.com/api/accounts/authorize?", url);
            Query = new Uri(url).Query.TrimStart('?').Split('&').Select(kv => kv.Split('='))
                .ToDictionary(kv => kv[0], kv => Uri.UnescapeDataString(kv[1]));
            var redirect = Query["redirect_uri"];
            var extra = callback(Query);
            _ = Task.Run(async () =>
            {
                using var http = new HttpClient();
                foreach (var stray in strays?.Invoke(redirect) ?? []) Answers.Add((await http.GetAsync(stray)).StatusCode);
                Answers.Add((await http.GetAsync($"{redirect}?{extra}")).StatusCode);
            });
        }
    }

    static (ChatGptAuth Auth, FakeOpenAi OpenAi) Make()
    {
        var openAi = new FakeOpenAi();
        return (new ChatGptAuth(new HttpClient(openAi), port: 0, clock: () => Now), openAi);
    }

    static string Ok(Dictionary<string, string> q, string client = Issued) => $"code=c-1&state={Uri.EscapeDataString(q["state"])}&client_id={client}";

    [Fact]
    public async Task A_first_sign_in_registers_exchanges_with_pkce_and_checks_the_id_token()
    {
        var (auth, openAi) = Make();
        var browser = new FakeBrowser(q => Ok(q));
        openAi.Token = _ => (HttpStatusCode.OK, Tokens(IdToken(browser.Nonce)));

        var (token, email) = await auth.SignInAsync(null, null, consent: false, browser.Open, default);

        var q = browser.Query;
        Assert.Equal("dynamic_agent_client", q["client_id"]);
        Assert.Equal("Couch Debrief", q["agent_name_hint"]);
        Assert.Equal("openid profile email offline_access resource.invoke chatgpt.tokens.use.direct", q["scope"]);
        Assert.Equal("https://api.openai.com/v1", q["resource"]);
        Assert.Equal("S256", q["code_challenge_method"]);
        Assert.Matches(@"^http://127\.0\.0\.1:\d+/auth/callback$", q["redirect_uri"]);
        Assert.False(q.ContainsKey("prompt"));
        Assert.False(q.ContainsKey("login_hint"));

        var form = Assert.Single(openAi.TokenForms);
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal(Issued, form["client_id"]); // the issued id, never dynamic_agent_client
        Assert.Equal("c-1", form["code"]);
        Assert.Equal(q["redirect_uri"], form["redirect_uri"]);
        Assert.Equal("https://api.openai.com/v1", form["resource"]);
        Assert.Equal(q["code_challenge"], ChatGptAuth.Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]))));

        Assert.Equal("mika@example.com", email);
        Assert.Equal((Issued, Sub, "at-1", "rt-1", Now.AddHours(1)), (token.ClientId, token.Subject, token.Access, token.Refresh, token.Expires));
        Assert.True(token.PlanUsage);
        Assert.Equal(token, ChatGptToken.FromJson(token.ToJson()));
    }

    [Fact]
    public async Task Without_the_plan_scope_the_sign_in_holds_but_plan_usage_is_off()
    {
        var (auth, openAi) = Make();
        var browser = new FakeBrowser(q => Ok(q));
        openAi.Token = _ => (HttpStatusCode.OK, Tokens(IdToken(browser.Nonce), "openid profile email offline_access resource.invoke"));
        var (token, _) = await auth.SignInAsync(null, null, false, browser.Open, default);
        Assert.False(token.PlanUsage);
    }

    [Fact]
    public async Task Turning_plan_usage_on_reuses_the_issued_client_and_asks_for_consent()
    {
        var (auth, openAi) = Make();
        var previous = new ChatGptToken(Issued, Sub, "old", "rt-old", Now, "openid email");
        var browser = new FakeBrowser(q => $"code=c-2&state={Uri.EscapeDataString(q["state"])}"); // a known client gets no client_id back
        openAi.Token = _ => (HttpStatusCode.OK, Tokens(IdToken(browser.Nonce)));

        var (token, _) = await auth.SignInAsync(previous, "mika@example.com", consent: true, browser.Open, default);

        Assert.Equal(Issued, browser.Query["client_id"]);
        Assert.Equal("consent", browser.Query["prompt"]);
        Assert.Equal("mika@example.com", browser.Query["login_hint"]);
        Assert.False(browser.Query.ContainsKey("agent_name_hint"));
        Assert.Equal(Issued, token.ClientId);
        Assert.True(token.PlanUsage);
    }

    [Fact]
    public async Task Another_account_than_the_saved_one_fails()
    {
        var (auth, openAi) = Make();
        var previous = new ChatGptToken(Issued, "someone-else", "old", "rt-old", Now, "openid");
        var browser = new FakeBrowser(q => Ok(q));
        openAi.Token = _ => (HttpStatusCode.OK, Tokens(IdToken(browser.Nonce)));
        var e = await Assert.ThrowsAsync<ChatGptSignInException>(() => auth.SignInAsync(previous, null, true, browser.Open, default));
        Assert.Equal(ChatGptState.Failed, e.State);
    }

    public static TheoryData<string, ChatGptState> BadCallbacks => new()
    {
        { "error=access_denied", ChatGptState.Cancelled },
        { "error=server_error", ChatGptState.Failed },
        { "code=c-1", ChatGptState.Failed }, // a new registration without the issued client id is incomplete
        { "code=c-1&client_id=dynamic_agent_client", ChatGptState.Failed },
        { "client_id=" + Issued, ChatGptState.Failed }, // no code
    };

    [Theory]
    [MemberData(nameof(BadCallbacks))]
    public async Task A_callback_that_cannot_finish_ends_the_sign_in(string extra, ChatGptState expected)
    {
        var (auth, openAi) = Make();
        var browser = new FakeBrowser(q => $"state={Uri.EscapeDataString(q["state"])}&{extra}");
        var e = await Assert.ThrowsAsync<ChatGptSignInException>(() => auth.SignInAsync(null, null, false, browser.Open, default));
        Assert.Equal(expected, e.State);
        Assert.Empty(openAi.TokenForms);
    }

    [Fact]
    public async Task A_stray_request_with_another_state_is_turned_away_and_the_real_callback_still_lands()
    {
        var (auth, openAi) = Make();
        var browser = new FakeBrowser(q => Ok(q), redirect => [$"{redirect}?code=evil&state=forged&client_id=oaiapp_evil", redirect.Replace("/auth/callback", "/favicon.ico")]);
        openAi.Token = _ => (HttpStatusCode.OK, Tokens(IdToken(browser.Nonce)));
        var (token, _) = await auth.SignInAsync(null, null, false, browser.Open, default);
        Assert.Equal([HttpStatusCode.BadRequest, HttpStatusCode.NotFound], browser.Answers[..2]);
        Assert.Equal("c-1", Assert.Single(openAi.TokenForms)["code"]);
        Assert.Equal(Issued, token.ClientId);
    }

    [Fact]
    public async Task A_callback_under_another_host_name_is_turned_away()
    {
        // A page that rebinds its own name to 127.0.0.1 sends its name as Host; only 127.0.0.1:<port> is the redirect.
        var (auth, openAi) = Make();
        HttpStatusCode? stray = null;
        var browser = new FakeBrowser(q => Ok(q), redirect =>
        {
            using var http = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, redirect + "?code=evil&client_id=oaiapp_evil");
            request.Headers.Host = "evil.example:" + new Uri(redirect).Port;
            stray = http.Send(request).StatusCode;
            return [];
        });
        openAi.Token = _ => (HttpStatusCode.OK, Tokens(IdToken(browser.Nonce)));
        var (token, _) = await auth.SignInAsync(null, null, false, browser.Open, default);
        Assert.Equal(HttpStatusCode.NotFound, stray);
        Assert.Equal("c-1", Assert.Single(openAi.TokenForms)["code"]);
        Assert.Equal(Issued, token.ClientId);
    }

    public static TheoryData<string> BadIdTokens => ["wrong-nonce", "wrong-audience", "wrong-key", "expired", "not-a-jwt"];

    [Theory]
    [MemberData(nameof(BadIdTokens))]
    public async Task An_id_token_that_does_not_check_out_fails(string how)
    {
        var (auth, openAi) = Make();
        var browser = new FakeBrowser(q => Ok(q));
        using var other = RSA.Create(2048);
        openAi.Token = _ => (HttpStatusCode.OK, Tokens(how switch
        {
            "wrong-nonce" => IdToken("not-the-nonce"),
            "wrong-audience" => IdToken(browser.Nonce, aud: "oaiapp_other"),
            "wrong-key" => IdToken(browser.Nonce, signer: other),
            "expired" => IdToken(browser.Nonce, exp: Now.AddMinutes(-5)),
            _ => "abc.def",
        }));
        var e = await Assert.ThrowsAsync<ChatGptSignInException>(() => auth.SignInAsync(null, null, false, browser.Open, default));
        Assert.Equal(ChatGptState.Failed, e.State);
    }

    [Theory]
    [InlineData("n")]
    [InlineData("e")]
    public async Task A_signing_key_missing_its_modulus_or_exponent_fails_cleanly(string drop)
    {
        var (auth, openAi) = Make();
        openAi.DropFromKey = drop;
        var browser = new FakeBrowser(q => Ok(q));
        openAi.Token = _ => (HttpStatusCode.OK, Tokens(IdToken(browser.Nonce)));
        var e = await Assert.ThrowsAsync<ChatGptSignInException>(() => auth.SignInAsync(null, null, false, browser.Open, default));
        Assert.Equal(ChatGptState.Failed, e.State);
    }

    [Fact]
    public void Printing_a_connection_never_shows_its_tokens()
    {
        var token = new ChatGptToken(Issued, Sub, "at-secret", "rt-secret", Now, "openid");
        foreach (var text in new[] { token.ToString(), new ChatGptAccount("mika@example.com", token).ToString(), $"{token}" })
        {
            Assert.DoesNotContain("at-secret", text);
            Assert.DoesNotContain("rt-secret", text);
        }
        Assert.Contains(Issued, token.ToString());
    }

    [Fact]
    public async Task An_exchange_openai_refuses_fails_and_offline_is_a_network_error()
    {
        var (auth, openAi) = Make();
        var browser = new FakeBrowser(q => Ok(q));
        openAi.Token = _ => (HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
        Assert.Equal(ChatGptState.Failed, (await Assert.ThrowsAsync<ChatGptSignInException>(() => auth.SignInAsync(null, null, false, browser.Open, default))).State);

        openAi.Offline = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => auth.SignInAsync(null, null, false, browser.Open, default));
    }

    [Fact]
    public async Task Cancelling_closes_the_listener()
    {
        var (auth, _) = Make();
        string? redirect = null;
        using var cts = new CancellationTokenSource();
        var signIn = auth.SignInAsync(null, null, false, url =>
        {
            redirect = Uri.UnescapeDataString(url.Split("redirect_uri=")[1].Split('&')[0]);
            cts.Cancel();
        }, cts.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signIn);
        using var http = new HttpClient();
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(redirect));
    }

    [Fact]
    public async Task Port_1455_is_used_when_free_else_any_free_port()
    {
        var openAi = new FakeOpenAi();
        var taken = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        try
        {
            var port = ((IPEndPoint)taken.LocalEndpoint).Port;
            var auth = new ChatGptAuth(new HttpClient(openAi), port, () => Now);
            var browser = new FakeBrowser(q => Ok(q));
            openAi.Token = _ => (HttpStatusCode.OK, Tokens(IdToken(browser.Nonce)));
            await auth.SignInAsync(null, null, false, browser.Open, default);
            Assert.DoesNotContain($":{port}/", browser.Query["redirect_uri"]);
        }
        finally { taken.Stop(); }
    }

    [Fact]
    public async Task A_refresh_sends_the_saved_client_and_keeps_the_scope_when_none_comes_back()
    {
        var (auth, openAi) = Make();
        var saved = new ChatGptToken(Issued, Sub, "at-old", "rt-old", Now, "openid offline_access chatgpt.tokens.use.direct");
        openAi.Token = _ => (HttpStatusCode.OK, """{"access_token":"at-2","refresh_token":"rt-2","token_type":"bearer","expires_in":3600}""");

        var fresh = await auth.RefreshAsync(saved, default);

        var form = Assert.Single(openAi.TokenForms);
        Assert.Equal(("refresh_token", Issued, "rt-old", "https://api.openai.com/v1"), (form["grant_type"], form["client_id"], form["refresh_token"], form["resource"]));
        Assert.Equal(("at-2", "rt-2", saved.Scope, Sub), (fresh.Access, fresh.Refresh, fresh.Scope, fresh.Subject));
    }

    [Theory]
    [InlineData("invalid_grant")]
    [InlineData("refresh_token_reused")]
    [InlineData("invalid_client")]
    public async Task A_refresh_openai_refuses_means_signing_in_again(string code)
    {
        var (auth, openAi) = Make();
        openAi.Token = _ => (HttpStatusCode.BadRequest, $$"""{"error":"{{code}}"}""");
        var e = await Assert.ThrowsAsync<ChatGptSignInException>(() => auth.RefreshAsync(new ChatGptToken(Issued, Sub, "a", "r", Now, "openid"), default));
        Assert.Equal(ChatGptState.SignedOut, e.State);
    }

    [Fact]
    public async Task A_busy_token_endpoint_is_not_a_sign_out()
    {
        var (auth, openAi) = Make();
        openAi.Token = _ => (HttpStatusCode.TooManyRequests, """{"error":"rate_limit_exceeded"}""");
        var e = await Assert.ThrowsAsync<ChatGptCoach.ApiException>(() => auth.RefreshAsync(new ChatGptToken(Issued, Sub, "a", "r", Now, "openid"), default));
        Assert.Equal(429, e.Status);
    }

    [Fact]
    public async Task A_refreshed_id_token_for_another_account_signs_out()
    {
        var (auth, openAi) = Make();
        openAi.Token = _ => (HttpStatusCode.OK, Tokens(IdToken(null, sub: "someone-else")));
        var e = await Assert.ThrowsAsync<ChatGptSignInException>(() => auth.RefreshAsync(new ChatGptToken(Issued, Sub, "a", "r", Now, "openid"), default));
        Assert.Equal(ChatGptState.SignedOut, e.State);
    }

    [Fact]
    public void A_token_refreshes_in_its_last_minute_and_a_broken_one_reads_as_none()
    {
        var t = new ChatGptToken(Issued, Sub, "a", "r", Now.AddSeconds(90), "openid");
        Assert.False(t.NeedsRefresh(Now));
        Assert.True(t.NeedsRefresh(Now.AddSeconds(31)));
        Assert.Null(ChatGptToken.FromJson("{not json"));
        Assert.Null(ChatGptToken.FromJson(null));
    }
}
