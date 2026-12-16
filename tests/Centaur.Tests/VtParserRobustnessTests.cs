using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// Parser robustness against malformed / adversarial sequences.
///
/// Ported from ghostty/src/terminal/Parser.zig ("csi: too many params"),
/// stream.zig ("stream: csi param too long"), and sgr.zig
/// ("sgr: direct color fg/bg missing color", "sgr: underline colon with
/// trailing separator and short slice" — both annotated "This used to crash").
///
/// These assert only that the parser recovers and keeps printing — they use
/// the existing API and should pass today, locking in that future SGR-style
/// work doesn't regress crash-safety.
/// </summary>
public class VtParserRobustnessTests
{
    readonly ScreenBuffer buffer;
    readonly VtParser parser;

    public VtParserRobustnessTests()
    {
        var theme = CatppuccinThemes.Macchiato;
        buffer = new ScreenBuffer(80, 24, theme);
        parser = new VtParser(buffer, theme);
    }

    [Fact]
    public void Sgr_TooManyParams_RecoversAndPrints()
    {
        parser.Send("\x1b[" + string.Concat(Enumerable.Repeat("1;", 200)) + "mX");
        Assert.Equal('X', buffer[0, 0].codepoint);
    }

    [Fact]
    public void Csi_ParamTooLong_RecoversAndPrints()
    {
        parser.Send("\x1b[11111111111111111111mX");
        Assert.Equal('X', buffer[0, 0].codepoint);
    }

    [Fact]
    public void Sgr_ColonAndSemicolonMixed_RecoversAndPrints()
    {
        parser.Send("\x1b[38:2:0:1:2:3;1mX");
        Assert.Equal('X', buffer[0, 0].codepoint);
    }

    [Fact]
    public void Sgr_DirectColorFgMissingColor_DoesNotCrash()
    {
        parser.Send("\x1b[38;5mX");
        Assert.Equal('X', buffer[0, 0].codepoint);
    }

    [Fact]
    public void Sgr_DirectColorBgMissingColor_DoesNotCrash()
    {
        parser.Send("\x1b[48;5mX");
        Assert.Equal('X', buffer[0, 0].codepoint);
    }

    [Fact]
    public void Sgr_UnderlineColonTrailingSeparator_DoesNotCrash()
    {
        // "ESC[58:4:m" historically tripped an assertion in Ghostty.
        parser.Send("\x1b[58:4:mX");
        Assert.Equal('X', buffer[0, 0].codepoint);
    }

    /// <summary>A huge count used to loop that many times under the buffer lock: a stray
    /// <c>CSI 99999999 P</c> froze the pane for seconds.</summary>
    [Theory]
    [InlineData('P')]
    [InlineData('@')]
    [InlineData('X')]
    [InlineData('L')]
    [InlineData('M')]
    [InlineData('S')]
    [InlineData('T')]
    public void HugeCount_FinishesPromptly(char final)
    {
        parser.Send("abc\x1b[1;2H");
        var watch = System.Diagnostics.Stopwatch.StartNew();

        for (int i = 0; i < 50; i++)
        {
            parser.Send($"\x1b[99999999{final}");
        }

        Assert.True(watch.ElapsedMilliseconds < 500, $"Took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void DeleteCharacters_MoreThanTheRestOfTheLine_BlanksTheTail()
    {
        parser.Send("abcdef\x1b[1;3H\x1b[99999999P");

        Assert.Equal('a', buffer[0, 0].codepoint);
        Assert.Equal('b', buffer[1, 0].codepoint);
        Assert.Equal(' ', buffer[2, 0].codepoint);
        Assert.Equal(' ', buffer[5, 0].codepoint);
    }

    [Fact]
    public void InsertCharacters_PastTheEndOfTheLine_BlanksTheTail()
    {
        parser.Send("abcdef\x1b[1;3H\x1b[2147483647@");

        Assert.Equal('b', buffer[1, 0].codepoint);
        Assert.Equal(' ', buffer[2, 0].codepoint);
        Assert.Equal(' ', buffer[79, 0].codepoint);
    }

    /// <summary>The parameter list is reused for every sequence and keeps its capacity, so an
    /// endless run of separators must not grow it without bound.</summary>
    [Fact]
    public void Csi_EndlessSeparators_DoNotGrowTheParameterList()
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes("\x1b[" + new string(';', 1_000_000));
        parser.Send("\x1b[1;2;3m");
        var before = GC.GetAllocatedBytesForCurrentThread();

        parser.Process(bytes);

        var grew = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(grew < 64 * 1024, $"Allocated {grew} bytes");
        parser.Send("mX");
        Assert.Equal('X', buffer[0, 0].codepoint);
    }

    /// <summary>An OSC with no terminator, such as from a program that crashed mid-title,
    /// swallows everything after it. That is expected; holding all of it is not.</summary>
    [Fact]
    public void Osc_Oversized_IsDroppedAndTheNextOneStillWorks()
    {
        var huge = System.Text.Encoding.ASCII.GetBytes(
            "\x1b]2;" + new string('a', 9 * 1024 * 1024) + "\a"
        );
        var before = GC.GetAllocatedBytesForCurrentThread();

        parser.Process(huge);

        var grew = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(grew < 20 * 1024 * 1024, $"Allocated {grew} bytes");
        Assert.NotEqual(9 * 1024 * 1024, parser.Osc.WindowTitle?.Length);

        parser.Send("\x1b]2;ok\a");
        Assert.Equal("ok", parser.Osc.WindowTitle);
    }
}
