using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace CouchDebrief.App;

/// <summary>Skipped: another one was still playing, or the volume was 0. Failed: no sound device, or not on Windows.</summary>
enum ChimeResult { Played, Skipped, Failed }

/// <summary>The reminder's sound. Windows plays it from memory and lets go of the audio device; between two sounds nothing is open and no thread waits.</summary>
static class Chime
{
    static int _playing;

    /// <summary>Plays it at this volume, 1 to 100, and never throws.</summary>
    public static Task<ChimeResult> Play(int volume) => OperatingSystem.IsWindows() ? Play(volume, PlayToEnd) : Task.FromResult(ChimeResult.Failed);

    internal static async Task<ChimeResult> Play(int volume, Func<byte[], bool> playToEnd)
    {
        if (volume <= 0 || Interlocked.Exchange(ref _playing, 1) == 1) return ChimeResult.Skipped;
        try { return await Task.Run(() => playToEnd(Wav(volume))).ConfigureAwait(false) ? ChimeResult.Played : ChimeResult.Failed; }
        catch (Exception) { return ChimeResult.Failed; } // a reminder without its sound is still a reminder
        finally { Volatile.Write(ref _playing, 0); }
    }

    /// <summary>The 16-bit WAV with its 44-byte header, turned down: PlaySound has no volume. Squared, so half of the slider sounds about half as loud.</summary>
    internal static byte[] Wav(int volume)
    {
        using var file = typeof(Chime).Assembly.GetManifestResourceStream("reminder.wav")!;
        var wav = new byte[file.Length];
        file.ReadExactly(wav);
        var gain = Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 2);
        for (var i = 44; i + 1 < wav.Length; i += 2)
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(i), (short)(BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(i)) * gain));
        return wav;
    }

    const uint SND_NODEFAULT = 0x2, SND_MEMORY = 0x4;

    /// <summary>Returns when the sound has ended (no SND_ASYNC), so the memory stays valid for as long as Windows reads it.</summary>
    static bool PlayToEnd(byte[] wav) => PlaySoundW(wav, 0, SND_MEMORY | SND_NODEFAULT);

    [DllImport("winmm.dll", ExactSpelling = true)]
    static extern bool PlaySoundW(byte[] sound, nint module, uint flags);
}
