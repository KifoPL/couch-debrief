using System.Text;
using CouchDebrief.RocketLeague;

namespace CouchDebrief.Tests;

/// <summary>The text of a reply that is still coming. Each one starts with the one before it, and so does the complete one.</summary>
public class SoFarTests
{
    [Theory]
    [InlineData("Four dou", "Four")]
    [InlineData("Four", "")]
    [InlineData("Four ", "Four")]
    [InlineData("\"Sit back.\" ", "Sit back.")]
    [InlineData("  “Two lines\nbecome one", "Two lines become")]
    [InlineData("He said \"go\" ", "He said \"go")] // the mark may be the last one, which goes
    [InlineData("First, ", "First")] // and a comma goes where a long reply is cut
    [InlineData("z\u0307ó", "")]
    [InlineData("z\u0307ó\u0142c\u0301 x", "żółć")]
    [InlineData("Nice 👨\u200d👩\u200d👧", "Nice")]
    [InlineData("Nice 👨\u200d👩\u200d👧 ", "Nice 👨\u200d👩\u200d👧")]
    [InlineData("ok\ud83d ", "ok")]
    public void Whole_words_only(string reply, string shown) => Assert.Equal(shown, CoachPrompt.SoFar(reply));

    static readonly string[] Bits =
    [
        " ", " ", " ", " ", "\n", "\r\n", "\t", "\u00a0", "\"", "“", "”", "'", ",", ";", ":", ".", "…", "a", "go", "double", "commit", "żółć", "z\u0307", "o\u0301", "e", "\u0301", "\u0328",
        "👍", "👍🏽", "👨\u200d👩\u200d👧", "\u200d", "\ufe0f", "🇵🇱", "\ud83d", "\ude00", "\ufffd", "\ufdd0", "각", "ᄀ", "ᅡ", "12-3",
    ];

    [Fact]
    public void Random_replies_cut_anywhere_only_ever_grow()
    {
        var random = new Random(125);
        for (var n = 0; n < 6000; n++)
        {
            var reply = string.Concat(Enumerable.Range(0, random.Next(1, 40)).Select(_ => Bits[random.Next(Bits.Length)]));
            var max = random.Next(4, 60);
            var last = "";
            for (var cut = 0; cut <= reply.Length; cut++) // also in the middle of an emoji
            {
                var shown = CoachPrompt.SoFar(reply[..cut], max);
                Assert.True(shown.StartsWith(last, StringComparison.Ordinal), $"«{last}» then «{shown}» in «{Escaped(reply)}», {max}");
                last = shown;
                // The reply may end here, or go on.
                var clean = CoachPrompt.Clean(reply[..cut], max);
                Assert.True(clean.StartsWith(shown, StringComparison.Ordinal), $"«{shown}» but «{clean}» in «{Escaped(reply[..cut])}», {max}");
                Assert.True(shown.Length < max && shown.IsNormalized() && shown.EnumerateRunes().All(r => r != Rune.ReplacementChar));
            }
        }
    }

    [Theory, InlineData(CoachPrompt.MaxTake), InlineData(CoachPrompt.MaxAnswer)]
    public void A_long_reply_stops_where_it_is_cut(int max)
    {
        var reply = string.Join(' ', Enumerable.Repeat("double commit,", 100));
        var clean = CoachPrompt.Clean(reply, max);
        Assert.Equal(clean, CoachPrompt.SoFar(reply, max) + "…");
    }

    static string Escaped(string s) => string.Concat(s.Select(c => c is > ' ' and < '\u007f' ? c.ToString() : $"\\u{(int)c:x4}"));
}
