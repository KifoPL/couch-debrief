using System.Threading.Channels;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.App.ViewModels;

/// <summary>The coach's words while they come in (issue #125): one bubble grows, a few times a second.</summary>
public partial class MainViewModel
{
    /// <summary>A reply that keeps moving still ends here.</summary>
    public static readonly TimeSpan LongestReply = TimeSpan.FromMinutes(2);
    /// <summary>The time between two changes of a growing bubble: about 12 a second, and 5 a second while Rocket League runs (a take is there in a second or two).</summary>
    TimeSpan GrowsEvery => TimeSpan.FromMilliseconds(GameRunning ? 200 : 85);
    /// <summary>Times the pieces of a reply; tests bring their own.</summary>
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Asks, and passes the raw text so far to <paramref name="show"/> on this thread. <see cref="TakeTimeout"/> without a piece, or
    /// <see cref="LongestReply"/> in all, cancels. A piece after the end reaches nothing.</summary>
    async Task<string> Listen(Func<Action<string>, CancellationToken, Task<string>> ask, Action<string> show, CancellationToken ct = default)
    {
        var silence = new CancellationTokenSource(TakeTimeout, Time); // not disposed: a late piece on another thread may still wind it
        using var cap = new CancellationTokenSource(LongestReply, Time);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(silence.Token, cap.Token, ct);
        var heard = Channel.CreateBounded<string>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest }); // only the newest text counts
        var reply = ask(text => { if (heard.Writer.TryWrite(text)) silence.CancelAfter(TakeTimeout); }, stop.Token);
        _ = Show();
        try { return await reply; }
        catch (OperationCanceledException) when (cap.IsCancellationRequested && !ct.IsCancellationRequested) { throw new CoachTakeException(TakeState.TooLong); }
        finally { heard.Writer.TryComplete(); }

        async Task Show()
        {
            while (!reply.IsCompleted && await heard.Reader.WaitToReadAsync())
            {
                if (reply.IsCompleted) return;
                if (heard.Reader.TryRead(out var text)) show(text);
                await Task.WhenAny(reply, Task.Delay(GrowsEvery, Time));
            }
        }
    }

    /// <summary>The line when no reply came, or not all of it, and there is nothing to do but try again.</summary>
    string NoReplyLine(TakeState state, string soFar) => soFar.Length > 0 ? "The rest of the answer never came." : state switch
    {
        TakeState.Timeout => $"No answer from the AI in {TakeTimeout.TotalSeconds:0} seconds.",
        TakeState.TooLong => $"No answer from the AI in {LongestReply.TotalMinutes:0} minutes.",
        _ => "Couldn't reach the AI.",
    };

    /// <summary>The next words of a reply go into its bubble, and nothing else changes.</summary>
    void Grow(object key, string words, string waiting)
    {
        if (Talk.FirstOrDefault(t => t.Key.Equals(key)) is { Ready: false } t) Words(t, words, waiting);
    }

    /// <summary>Unfinished words take the place of the waiting line; a screen reader keeps that line until they are complete.</summary>
    static void Words(TalkItem t, string words, string waiting)
    {
        (t.Spoken, t.Note) = words.Length > 0 ? (waiting, "") : (null, waiting);
        t.Text = words;
    }
}

/// <summary>One time the coach is asked for a summary. It outlives its session when the game starts with some of its words already shown.</summary>
sealed class SummaryAsk(SessionVsUsual numbers, SessionDebrief session)
{
    public SessionVsUsual Numbers => numbers;
    /// <summary>As it goes on file, without the words.</summary>
    public SessionDebrief Session => session;
    public TakeState State;
    public string SoFar = "";
}
