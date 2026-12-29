using System.Text;
using Avalonia.Input;
using Centaur.App;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// Who gets Ctrl+R, routed the way <see cref="TerminalControl"/> routes it: Centaur's history
/// search while the integrated shell sits at its prompt, the running program otherwise - and
/// Ctrl+Shift+R for the search whatever is running.
/// </summary>
public class HistorySearchRoutingTests : TempDirectory
{
    const string promptEnd = "\x1b]133;B\a";
    const string ctrlR = "\x12";

    readonly VtParser parser;
    readonly TerminalInput input;
    readonly KeyShortcutTable shortcuts;
    readonly List<byte[]> sent = [];
    int searchesOpened;

    public HistorySearchRoutingTests()
    {
        var theme = CatppuccinThemes.Macchiato;
        parser = new VtParser(new ScreenBuffer(80, 24, theme), theme);
        var suggestions = new InlineSuggestions(
            new SuggestionState(),
            parser,
            new object(),
            () => { },
            () => @"C:\Code"
        )
        {
            Post = _ => { },
        };

        input = RecordingTerminalInput.Create(TempFile("settings.json"), suggestions, parser, sent);
        shortcuts = input.AddHistorySearchKeys(new KeyShortcutTable(), () => searchesOpened++);
    }

    void Output(string text) => parser.Process(Encoding.UTF8.GetBytes(text));

    // OnKeyDown, minus Avalonia: a shortcut that claims the key wins, otherwise its bytes go
    // to the shell.
    void Press(Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (shortcuts.TryHandle(key, modifiers))
        {
            return;
        }

        var bytes = input.Encode(key, modifiers);
        if (bytes != null)
        {
            sent.Add(bytes);
        }
    }

    string Sent() => string.Concat(sent.Select(b => Encoding.UTF8.GetString(b)));

    [Fact]
    public void CtrlR_AtPrompt_OpensSearch()
    {
        Output(@"PS C:\Code> " + promptEnd);

        Press(Key.R, KeyModifiers.Control);

        Assert.Equal(1, searchesOpened);
        Assert.Empty(sent);
    }

    /// <summary>Enter launched wsl, ssh or a REPL: its own reverse search gets the key.</summary>
    [Fact]
    public void CtrlR_WhileACommandRuns_ReachesTheProgram()
    {
        Output(@"PS C:\Code> " + promptEnd);
        Press(Key.Enter);
        sent.Clear();

        Press(Key.R, KeyModifiers.Control);

        Assert.Equal(0, searchesOpened);
        Assert.Equal(ctrlR, Sent());
    }

    [Fact]
    public void CtrlR_BackAtThePrompt_OpensSearchAgain()
    {
        Output(@"PS C:\Code> " + promptEnd);
        Press(Key.Enter);
        Output("\r\n" + @"PS C:\Code> " + promptEnd);

        Press(Key.R, KeyModifiers.Control);

        Assert.Equal(1, searchesOpened);
    }

    [Fact]
    public void CtrlR_OnAlternateScreen_ReachesTheProgram()
    {
        Output(@"PS C:\Code> " + promptEnd + "\x1b[?1049h");

        Press(Key.R, KeyModifiers.Control);

        Assert.Equal(0, searchesOpened);
        Assert.Equal(ctrlR, Sent());
    }

    /// <summary>A shell without integration never marks its prompt, so the key is its own.</summary>
    [Fact]
    public void CtrlR_WithoutIntegration_ReachesTheShell()
    {
        Output(@"C:\Code>");

        Press(Key.R, KeyModifiers.Control);

        Assert.Equal(0, searchesOpened);
        Assert.Equal(ctrlR, Sent());
    }

    /// <summary>Ctrl+T and friends may start fzf from inside the line editor, and a paste left to
    /// the editor would be lost on it.</summary>
    [Fact]
    public void ChordSentToTheShell_EndsItsPasteOffer()
    {
        Output(@"PS C:\Code> " + "\x1b]133;B;paste=1\a");
        Assert.True(input.Prompt.CanPasteLine("dotnet build"));

        Press(Key.T, KeyModifiers.Control);

        Assert.False(input.Prompt.CanPasteLine("dotnet build"));
    }

    [Fact]
    public void CtrlShiftR_WhileACommandRuns_OpensSearch()
    {
        Output(@"PS C:\Code> " + promptEnd);
        Press(Key.Enter);
        sent.Clear();

        Press(Key.R, KeyModifiers.Control | KeyModifiers.Shift);

        Assert.Equal(1, searchesOpened);
        Assert.Empty(sent);
    }
}
