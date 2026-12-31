using System.IO.Pipelines;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using CouchDebrief.App.ViewModels;

namespace CouchDebrief.App;

/// <summary>Reads a reply that an AI sends piece by piece (server-sent events), away from the UI thread.</summary>
static class EventStream
{
    /// <summary>Each event's JSON; null is the closing <c>[DONE]</c>. Anything else throws <see cref="CoachTakeException"/> (Failed).</summary>
    public static async IAsyncEnumerable<JsonNode?> ReadAsync(Stream stream, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var e in SseParser.Create(stream).EnumerateAsync(ct).ConfigureAwait(false))
            yield return e.Data.Trim() == "[DONE]" ? null : Parse(e.Data);
    }

    /// <summary>What the body is, by its first character: a server may leave the content type out or get it wrong. Nothing is read past that character
    /// before it is known, and the stream returned starts at the beginning. An event never starts with a brace.</summary>
    public static async Task<(bool Json, Stream Body)> PeekAsync(Stream body, CancellationToken ct)
    {
        var pipe = PipeReader.Create(body);
        while (true)
        {
            var read = await pipe.ReadAsync(ct).ConfigureAwait(false);
            foreach (var part in read.Buffer)
                foreach (var b in part.Span)
                {
                    if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0xEF or 0xBB or 0xBF) continue; // space, or a byte order mark
                    pipe.AdvanceTo(read.Buffer.Start);
                    return (b is (byte)'{' or (byte)'[', pipe.AsStream());
                }
            pipe.AdvanceTo(read.Buffer.Start, read.Buffer.End);
            if (read.IsCompleted) return (false, pipe.AsStream());
        }
    }

    static JsonNode Parse(string data)
    {
        try { return JsonNode.Parse(data) ?? throw new CoachTakeException(TakeState.Failed); }
        catch (JsonException) { throw new CoachTakeException(TakeState.Failed); }
    }
}
