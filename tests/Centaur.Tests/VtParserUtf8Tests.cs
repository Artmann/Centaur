using System.Text;
using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

public class VtParserUtf8Tests
{
    readonly TerminalTheme theme = CatppuccinThemes.Macchiato;

    [Fact]
    public void Utf8_TwoByteChar_RendersCorrectly()
    {
        var buffer = new ScreenBuffer(80, 24);
        var parser = new VtParser(buffer, theme);

        // © = U+00A9 = 0xC2 0xA9
        parser.Process(new byte[] { 0xC2, 0xA9 });

        Assert.Equal('©', buffer[0, 0].codepoint);
    }

    [Fact]
    public void Utf8_ThreeByteChar_BoxDrawing_RendersCorrectly()
    {
        var buffer = new ScreenBuffer(80, 24);
        var parser = new VtParser(buffer, theme);

        // ─ = U+2500 = 0xE2 0x94 0x80
        parser.Process(new byte[] { 0xE2, 0x94, 0x80 });

        Assert.Equal('─', buffer[0, 0].codepoint);
    }

    [Fact]
    public void Utf8_MultipleBoxDrawingChars_RenderCorrectly()
    {
        var buffer = new ScreenBuffer(80, 24);
        var parser = new VtParser(buffer, theme);

        // ┌─┐ = three 3-byte UTF-8 characters
        var bytes = Encoding.UTF8.GetBytes("┌─┐");
        parser.Process(bytes);

        Assert.Equal('┌', buffer[0, 0].codepoint);
        Assert.Equal('─', buffer[1, 0].codepoint);
        Assert.Equal('┐', buffer[2, 0].codepoint);
    }

    [Fact]
    public void Utf8_MixedAsciiAndMultibyte_RenderCorrectly()
    {
        var buffer = new ScreenBuffer(80, 24);
        var parser = new VtParser(buffer, theme);

        var bytes = Encoding.UTF8.GetBytes("hi─ok");
        parser.Process(bytes);

        Assert.Equal('h', buffer[0, 0].codepoint);
        Assert.Equal('i', buffer[1, 0].codepoint);
        Assert.Equal('─', buffer[2, 0].codepoint);
        Assert.Equal('o', buffer[3, 0].codepoint);
        Assert.Equal('k', buffer[4, 0].codepoint);
    }

    [Fact]
    public void Utf8_FourByteEmoji_FillsOneWideCell()
    {
        var buffer = new ScreenBuffer(80, 24);
        var parser = new VtParser(buffer, theme);

        // bun install's progress line: a truck emoji, U+1F69A, outside the BMP. Split into
        // its two UTF-16 surrogates it used to land as two unrenderable halves.
        parser.Send("\U0001F69A touch");

        Assert.Equal(0x1F69A, buffer[0, 0].codepoint);
        Assert.Equal(Cell.WideSpacer, buffer[1, 0].codepoint);
        Assert.Equal(' ', buffer[2, 0].codepoint);
        Assert.Equal('t', buffer[3, 0].codepoint);
    }

    [Fact]
    public void Utf8_FourByteNarrowChar_FillsOneCell()
    {
        var buffer = new ScreenBuffer(80, 24);
        var parser = new VtParser(buffer, theme);

        // A Nerd Font icon in plane 15's private use area: outside the BMP but one column wide.
        parser.Send("\U000F0001x");

        Assert.Equal(0xF0001, buffer[0, 0].codepoint);
        Assert.Equal('x', buffer[1, 0].codepoint);
        Assert.Equal(2, buffer.cursorX);
    }

    [Fact]
    public void Utf8_WideCjkChar_AdvancesTwoColumns()
    {
        var buffer = new ScreenBuffer(80, 24);
        var parser = new VtParser(buffer, theme);

        parser.Send("\u4E2Dx");

        Assert.Equal(0x4E2D, buffer[0, 0].codepoint);
        Assert.Equal(Cell.WideSpacer, buffer[1, 0].codepoint);
        Assert.Equal('x', buffer[2, 0].codepoint);
        Assert.Equal(3, buffer.cursorX);
    }

    [Fact]
    public void Utf8_WideCharInLastColumn_WrapsToNextRow()
    {
        var buffer = new ScreenBuffer(5, 3);
        var parser = new VtParser(buffer, theme);

        parser.Send("abcd\U0001F69A");

        Assert.Equal(' ', buffer[4, 0].codepoint);
        Assert.Equal(0x1F69A, buffer[0, 1].codepoint);
        Assert.Equal(Cell.WideSpacer, buffer[1, 1].codepoint);
    }

    [Fact]
    public void Utf8_OverwritingHalfAWideChar_ClearsTheOtherHalf()
    {
        var buffer = new ScreenBuffer(80, 24);
        var parser = new VtParser(buffer, theme);

        parser.Send("\U0001F69A\U0001F69A");
        parser.Send("\x1b[1Ga\x1b[4Gb");

        Assert.Equal('a', buffer[0, 0].codepoint);
        Assert.Equal(' ', buffer[1, 0].codepoint);
        Assert.Equal(' ', buffer[2, 0].codepoint);
        Assert.Equal('b', buffer[3, 0].codepoint);
    }

    [Fact]
    public void Utf8_SplitAcrossProcessCalls_RendersCorrectly()
    {
        var buffer = new ScreenBuffer(80, 24);
        var parser = new VtParser(buffer, theme);

        // ─ = 0xE2 0x94 0x80, split across two Process calls
        parser.Process(new byte[] { 0xE2 });
        parser.Process(new byte[] { 0x94, 0x80 });

        Assert.Equal('─', buffer[0, 0].codepoint);
    }
}
