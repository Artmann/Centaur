using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// OSC 7 — report working directory.
///
/// Ported from ghostty/src/terminal/osc/parsers/report_pwd.zig
/// (tests "OSC 7: report pwd", "OSC 7: report pwd empty"). The payload is a
/// file:// URI; Centaur tracks it to power CWD-aware new tabs/splits.
///
/// Intended API (not yet implemented): VtParser exposes
/// string? WorkingDirectory, set from the OSC 7 payload.
/// </summary>
public class VtParserOscCwdTests
{
    readonly VtParser parser;

    public VtParserOscCwdTests()
    {
        var theme = CatppuccinThemes.Macchiato;
        parser = new VtParser(new ScreenBuffer(80, 24, theme), theme);
    }

    [Fact]
    public void Osc7_ReportsWorkingDirectory()
    {
        parser.Send("\x1b]7;file:///tmp/example\a");
        Assert.Equal("file:///tmp/example", parser.Osc.WorkingDirectory);
    }

    [Fact]
    public void Osc7_Empty_SetsEmptyWorkingDirectory()
    {
        parser.Send("\x1b]7;\a");
        Assert.Equal("", parser.Osc.WorkingDirectory);
    }

    [Theory]
    [InlineData("file://PC/C:/Users/me/My%20Code", @"C:\Users\me\My Code")]
    [InlineData("file://PC/C:/Users/me/Kod/Åsa", @"C:\Users\me\Kod\Åsa")]
    [InlineData("file://PC/C:/Users/me/Kod/%C3%85sa", @"C:\Users\me\Kod\Åsa")]
    [InlineData("file://PC/C:/", @"C:\")]
    [InlineData("file://server/share/proj", @"\\server\share\proj")]
    [InlineData("http://x/y", null)]
    [InlineData("", null)]
    [InlineData("garbage", null)]
    public void ToPath_Decodes(string payload, string? expected)
    {
        Assert.Equal(expected, OscCwd.ToPath(payload));
    }

    [Fact]
    public void Osc7_RaisesWorkingDirectoryReported()
    {
        string? reported = null;
        parser.Osc.WorkingDirectoryReported += path => reported = path;

        parser.Send("\x1b]7;file://PC/C:/Users/me/My%20Code\a");

        Assert.Equal(@"C:\Users\me\My Code", reported);
    }

    [Fact]
    public void Osc7_NotAFileUri_DoesNotRaiseWorkingDirectoryReported()
    {
        var raised = false;
        parser.Osc.WorkingDirectoryReported += _ => raised = true;

        parser.Send("\x1b]7;garbage\a");

        Assert.False(raised);
    }
}
