using CouchDebrief.App.ViewModels;
using Microsoft.Copilot;
using Microsoft.Copilot.Rpc;

namespace CouchDebrief.App;

/// <summary>
/// The coach through the player's own GitHub Copilot plan, with the official Copilot SDK and the runtime <see cref="CopilotInstaller"/> downloads.
/// The SDK runs as a plain chat: <see cref="CopilotClientMode.Empty"/>, no tools, every permission request denied, model "auto"
/// (Copilot Free only allows auto). Usage counts against the signed-in player's allowance.
/// </summary>
public static class CopilotCoach
{
    /// <summary>The app's own folder, one above Velopack's "current": it survives updates and goes with an uninstall. Tests and manual runs point it elsewhere.</summary>
    public static string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CouchDebrief");
    /// <summary>Where the runtime keeps its data; never the player's own ~/.copilot.</summary>
    static string Home => Path.Combine(Folder, "copilot");
    /// <summary>The runtime's files.</summary>
    public static string RuntimeRoot => Path.Combine(Folder, "copilot-runtime");
    /// <summary>The downloaded copilot-runtime.exe (<see cref="CopilotInstaller.Exe"/>). The app sets it on start.</summary>
    public static string? RuntimeExe { get; set; }
    /// <summary>A take or sign-in started the runtime in this process, so Windows won't delete its files before a restart.</summary>
    public static bool Loaded { get; private set; }

    /// <summary>
    /// Asks Copilot with the system and user prompt and returns the reply as it came (<see cref="CoachClient"/> cleans it). <paramref name="token"/> gives the token to use,
    /// already refreshed when it was running low (each take is one short session, well inside the token's life). Throws
    /// <see cref="CoachTakeException"/>: a sign-in GitHub turned down is BadKey, a used-up allowance UsedUp, a rate limit RateLimited.
    /// This holds for every step, starting the runtime and opening the session as much as the call itself.
    /// <paramref name="soFar"/> gets the raw text so far with every piece, on any thread.
    /// </summary>
    public static async Task<string> AskAsync(CopilotToken token, string system, string user, CancellationToken ct, CopilotConnect? connect = null,
        Action<string>? soFar = null)
    {
        try
        {
            await using var chat = await (connect ?? ConnectAsync)(token.Access, ct);
            return await chat.AskAsync(system, user, soFar, ct) ?? "";
        }
        catch (Exception e) when (Unclassified(e)) { throw Classify(null, null, null, e.Message); }
    }

    /// <summary>Signs the token in and makes one tiny call, so a missing plan shows in Settings rather than on the first game.
    /// Throws <see cref="CopilotSignInException"/> (NoPlan) when the account can't use Copilot, at whichever step GitHub says so.</summary>
    public static async Task<CopilotAccount> CheckPlanAsync(CopilotToken token, CancellationToken ct, CopilotConnect? connect = null)
    {
        string? login = null;
        try
        {
            await using var chat = await (connect ?? ConnectAsync)(token.Access, ct);
            login = await chat.LoginAsync(ct);
            if (login is not { Length: > 0 }) throw new CopilotSignInException(CopilotState.Failed);
            try { await chat.AskAsync("Reply with the single word OK.", "OK?", null, ct); }
            catch (Exception e) when (AsTake(e)?.Kind == TakeState.UsedUp) { } // a spent allowance still is a plan
            return new CopilotAccount(login);
        }
        // No plan, or an organization policy that blocks Copilot: both read as "no plan".
        catch (Exception e) when (AsTake(e)?.Kind == TakeState.BadKey)
        {
            throw new CopilotSignInException(CopilotState.NoPlan, login);
        }
    }

    /// <summary>An error the SDK threw that still needs reading as a take state.</summary>
    static bool Unclassified(Exception e) => e is not (OperationCanceledException or CoachTakeException or CopilotSignInException);

    static CoachTakeException? AsTake(Exception e) => e as CoachTakeException ?? (Unclassified(e) ? Classify(null, null, null, e.Message) : null);

    /// <summary>The real runtime: starts it in-process with the token.</summary>
    static async Task<ICopilotChat> ConnectAsync(string accessToken, CancellationToken ct) => new SdkChat(await StartAsync(accessToken, ct));

    sealed class SdkChat(CopilotClient client) : ICopilotChat
    {
        public async Task<string?> LoginAsync(CancellationToken ct) =>
            await client.GetAuthStatusAsync(ct) is { IsAuthenticated: true, Login: { Length: > 0 } login } ? login : null;

        public async Task<string?> AskAsync(string system, string prompt, Action<string>? soFar, CancellationToken ct)
        {
            await using var session = await OpenAsync(client, system, streams: soFar is not null, ct);
            return await SendAsync(session, prompt, soFar, ct);
        }

        public ValueTask DisposeAsync() => client.DisposeAsync();
    }

    static async Task<CopilotClient> StartAsync(string accessToken, CancellationToken ct)
    {
        if (!File.Exists(RuntimeExe)) throw new CoachTakeException(TakeState.NoRuntime); // removed since the take was asked
        // The SDK looks here for a runtime it did not ship itself. Set over any value of the player's own: only the pinned version fits the SDK.
        Environment.SetEnvironmentVariable("COPILOT_CLI_PATH", RuntimeExe);
        Loaded = true;
        var client = new CopilotClient(new CopilotClientOptions
        {
            Mode = CopilotClientMode.Empty,
            Runtime = RuntimeConnection.ForInProcess(Home),
            GitHub = new ClientGitHubOptions { Token = accessToken, UseLoggedInUser = false }, // false also ignores GH_TOKEN and friends
        });
        try { await client.StartAsync(ct); }
        catch { await client.DisposeAsync(); throw; }
        return client;
    }

    static Task<CopilotSession> OpenAsync(CopilotClient client, string system, bool streams, CancellationToken ct) =>
        client.CreateSessionAsync(new CreateSessionOptions
        {
            Model = "auto",
            SystemMessage = new SystemMessageConfig { Mode = SystemMessageMode.Replace, Content = system },
            Events = new SessionEventOptions { Streaming = streams },
            Tools = new SessionToolOptions { AvailableTools = [] },
            Permissions = new SessionPermissionOptions { OnRequest = DenyAll },
        }, ct);

    // No tools are offered, so nothing should ask; anything that does is turned down. The SDK marks this API as evaluation-only.
#pragma warning disable MCPSDK001
    static Task<PermissionDecision> DenyAll(PermissionRequest request, PermissionInvocation invocation) =>
        Task.FromResult(PermissionDecision.Reject("Couch Debrief allows no tools."));
#pragma warning restore MCPSDK001

    /// <summary>Puts the pieces of a message together. The runtime names the message each one belongs to: another one starts the text again.</summary>
    internal static Action<string?, string?> Pieces(Action<string> soFar)
    {
        var (message, text) = ((string?)null, "");
        return (id, piece) =>
        {
            if (id != message) (message, text) = (id, "");
            if (piece is { Length: > 0 }) soFar(text += piece);
        };
    }

    /// <summary>
    /// Leaves out text that is surely not the answer: a sub-agent's (an agent id), a message whose start names another phase than the response, and output
    /// that Copilot's Fusion may still throw away (Fusion without a commit id). A model without phases names none: its text is the answer.
    /// The complete text decides at the end anyway. A message that starts, also the same one again, starts the text again.
    /// </summary>
#pragma warning disable MCPSDK001 // Fusion is marked as evaluation-only: a package update that changes it breaks the build here
    internal static Action<SessionEvent> OnlyTheAnswer(Action<string?, string?> heard)
    {
        var hidden = new HashSet<string>(); // the messages that may not show; one without an id is ""
        return e =>
        {
            if (e.AgentId is not null) return;
            if (e is AssistantMessageStartEvent { Data: { } start }) // the SDK also reads an event whose data is null
            {
                if (start is { Phase: null or "response", Fusion: null or { CommitId: not null } })
                {
                    hidden.Remove(start.MessageId ?? "");
                    heard(null, null);
                }
                else hidden.Add(start.MessageId ?? "");
            }
            else if (e is AssistantMessageDeltaEvent { Data: { } piece } && !hidden.Contains(piece.MessageId ?? ""))
            {
                if (piece.Fusion is null or { CommitId: not null }) heard(piece.MessageId, piece.DeltaContent);
                else hidden.Add(piece.MessageId ?? ""); // the rest of it would have a hole
            }
        };
    }
#pragma warning restore MCPSDK001

    /// <summary>An error that says nothing about itself is still an error.</summary>
    internal static SessionErrorData ErrorOf(SessionErrorEvent e) => e.Data ?? new SessionErrorData { ErrorType = "", Message = "" };

    static async Task<string?> SendAsync(CopilotSession session, string prompt, Action<string>? soFar, CancellationToken ct)
    {
        SessionErrorData? error = null;
        using var errors = session.On<SessionErrorEvent>(e => error = ErrorOf(e));
        using var pieces = soFar is null ? null : session.On(OnlyTheAnswer(Pieces(soFar)));
        try
        {
            // A streamed reply is timed by the caller, piece by piece; this must not cut it earlier.
            var reply = await session.SendAndWaitAsync(new MessageOptions { Prompt = prompt }, soFar is null ? TimeSpan.FromSeconds(60) : MainViewModel.LongestReply, ct);
            if (error is not null) throw Classify(error.ErrorType, error.ErrorCode, error.RetryAfterSeconds, error.Message);
            return reply?.Data?.Content;
        }
        catch (Exception e) when (e is not (OperationCanceledException or CoachTakeException))
        {
            throw error is not null ? Classify(error.ErrorType, error.ErrorCode, error.RetryAfterSeconds, error.Message) : Classify(null, null, null, e.Message);
        }
    }

    /// <summary>
    /// What a Copilot error means for the coach. Not signed in, a token GitHub turned down (401) or no access (403) is BadKey,
    /// "GitHub signed you out"; a spent allowance (quota, HTTP 402, the AI-credit cap) is UsedUp; a rate limit is RateLimited.
    /// </summary>
    public static CoachTakeException Classify(string? type, string? code, double? retryAfterSeconds, string? message)
    {
        var m = message ?? "";
        if (type is "authentication" or "authorization" or "policy" || code is "no_account" || m.Contains("401") || m.Contains("403")
            || m.Contains("Unauthorized", StringComparison.OrdinalIgnoreCase) || m.Contains("not authenticated", StringComparison.OrdinalIgnoreCase)
            || m.Contains("unauthenticated", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Forbidden", StringComparison.OrdinalIgnoreCase))
            return new CoachTakeException(TakeState.BadKey);
        if (type is "quota" or "session_limits" || code is "ai_credit_soft_cap_exhausted" || m.Contains("402"))
            return new CoachTakeException(TakeState.UsedUp);
        if (type is "rate_limit")
            return new CoachTakeException(TakeState.RateLimited, retryAfterSeconds is > 0 and var s ? TimeSpan.FromSeconds(s) : null);
        return new CoachTakeException(TakeState.Failed);
    }
}

/// <summary>Starts Copilot with a token; the seam tests use to fail any step.</summary>
public delegate Task<ICopilotChat> CopilotConnect(string accessToken, CancellationToken ct);

/// <summary>A started Copilot runtime, as the coach uses it.</summary>
public interface ICopilotChat : IAsyncDisposable
{
    /// <summary>The signed-in GitHub login, or null when the token isn't signed in.</summary>
    Task<string?> LoginAsync(CancellationToken ct);

    /// <summary>Opens a session with the system prompt and sends one prompt; returns the reply. <paramref name="soFar"/> gets the text so far with every piece, on any thread.</summary>
    Task<string?> AskAsync(string system, string prompt, Action<string>? soFar, CancellationToken ct);
}
