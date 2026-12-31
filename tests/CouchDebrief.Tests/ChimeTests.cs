using System.Buffers.Binary;
using CouchDebrief.App;

namespace CouchDebrief.Tests;

/// <summary>The reminder's sound, with a stand-in for the PC's sound device.</summary>
public class ChimeTests
{
    static short[] Samples(byte[] wav) => [.. Enumerable.Range(0, (wav.Length - 44) / 2).Select(i => BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + 2 * i)))];

    [Fact]
    public void The_app_ships_the_sound_and_turns_it_down()
    {
        var full = Chime.Wav(100);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(full, 0, 4));
        Assert.Equal("data", System.Text.Encoding.ASCII.GetString(full, 36, 4)); // so the samples start at 44
        Assert.Equal(full.Length - 44, BinaryPrimitives.ReadInt32LittleEndian(full.AsSpan(40)));
        Assert.Equal(16, BinaryPrimitives.ReadInt16LittleEndian(full.AsSpan(34)));

        var half = Chime.Wav(50);
        Assert.Equal(full[..44], half[..44]);
        Assert.Equal(Samples(full).Select(s => (short)(s * 0.25)), Samples(half));
        Assert.True(Samples(full).Max() > 10_000);
    }

    // One test: only one sound plays at a time in the whole app.
    [Fact]
    public async Task It_plays_off_this_thread_one_at_a_time_and_never_throws()
    {
        using var end = new ManualResetEventSlim();
        var played = 0;
        var first = Chime.Play(70, _ => { played++; return end.Wait(TimeSpan.FromSeconds(20)); }); // blocks its own thread only
        Assert.False(first.IsCompleted);
        Assert.Equal(ChimeResult.Skipped, await Chime.Play(70, _ => { played++; return true; }));
        end.Set();
        Assert.Equal(ChimeResult.Played, await first);
        Assert.Equal(1, played);

        Assert.Equal(ChimeResult.Failed, await Chime.Play(70, _ => throw new DllNotFoundException()));
        Assert.Equal(ChimeResult.Failed, await Chime.Play(70, _ => false)); // no sound device
        Assert.Equal(ChimeResult.Skipped, await Chime.Play(0, _ => { played++; return true; }));
        Assert.Equal(1, played);
        Assert.Equal(ChimeResult.Played, await Chime.Play(70, _ => true)); // free again after each of them
    }
}
