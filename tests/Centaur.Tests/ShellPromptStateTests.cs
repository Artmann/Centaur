using System.Text;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// Whether the pane's own shell is sitting at its prompt, which is what decides who gets
/// Ctrl+R: Centaur's history search at the prompt, the running program everywhere else.
/// </summary>
public class ShellPromptStateTests
{
    const string promptEnd = "\x1b]133;B\a";
    const string pastingPromptEnd = "\x1b]133;B;paste=1\a";

    readonly VtParser parser;
    readonly ShellPromptState prompt;

    public ShellPromptStateTests()
    {
        var theme = CatppuccinThemes.Macchiato;
        parser = new VtParser(new ScreenBuffer(80, 24, theme), theme);
        prompt = new ShellPromptState(parser);
    }

    void Output(string text) => parser.Process(Encoding.UTF8.GetBytes(text));

    /// <summary>A shell without integration never marks its prompt, so nothing proves the
    /// keyboard is the shell's own and the program keeps the key.</summary>
    [Fact]
    public void BeforeAnyPromptMark_NotAtPrompt()
    {
        Output(@"C:\Code>");

        Assert.False(prompt.AtPrompt);
    }

    [Fact]
    public void PromptEnded_AtPrompt()
    {
        Output(@"PS C:\Code> " + promptEnd);

        Assert.True(prompt.AtPrompt);
    }

    /// <summary>Between Enter and the next prompt the command owns the terminal - wsl, ssh,
    /// a REPL or a TUI on the main screen.</summary>
    [Fact]
    public void CommandSubmitted_NotAtPromptUntilNextPrompt()
    {
        Output(@"PS C:\Code> " + promptEnd);

        prompt.NoteCommandSubmitted();

        Assert.False(prompt.AtPrompt);

        Output("\r\nsome output\r\n" + @"PS C:\Code> " + promptEnd);

        Assert.True(prompt.AtPrompt);
    }

    [Fact]
    public void OnAlternateScreen_NotAtPrompt()
    {
        Output(@"PS C:\Code> " + promptEnd);

        Output("\x1b[?1049h");

        Assert.False(prompt.AtPrompt);

        Output("\x1b[?1049l");

        Assert.True(prompt.AtPrompt);
    }

    /// <summary>Type-ahead and multi-line pastes start commands after the prompt mark, with no
    /// Enter for the pane to see. The shell's own mark covers them.</summary>
    [Fact]
    public void CommandStarted_NotAtPrompt()
    {
        Output(@"PS C:\Code> " + pastingPromptEnd);

        Output("\x1b]133;C\a");

        Assert.False(prompt.AtPrompt);
        Assert.False(prompt.CanPasteLine("dotnet build"));
    }

    [Fact]
    public void PromptOfferingPaste_TakesASingleLine()
    {
        Output(@"PS C:\Code> " + pastingPromptEnd);

        Assert.True(prompt.CanPasteLine("dotnet build"));
    }

    [Fact]
    public void PromptNotOfferingPaste_TakesNothing()
    {
        Output(@"PS C:\Code> " + pastingPromptEnd);
        Output("\r\n" + @"PS C:\Code> " + promptEnd);

        Assert.False(prompt.CanPasteLine("dotnet build"));
    }

    /// <summary>A pasted line break runs the line, which the editor's own paste would not do.</summary>
    [Theory]
    [InlineData("dotnet build\r\n")]
    [InlineData("cd src\ndotnet build")]
    [InlineData("cd src\rdotnet build")]
    public void MultipleLines_AreNotLeftToTheLineEditor(string text)
    {
        Output(@"PS C:\Code> " + pastingPromptEnd);

        Assert.False(prompt.CanPasteLine(text));
    }

    /// <summary>A chord may have a key handler that hands the keyboard to a program without the
    /// line ending - fzf's history search - so it ends the certainty until the next prompt.</summary>
    [Fact]
    public void AfterAChord_NothingIsLeftToTheLineEditorUntilNextPrompt()
    {
        Output(@"PS C:\Code> " + pastingPromptEnd);

        prompt.NoteChordSent();

        Assert.True(prompt.AtPrompt);
        Assert.False(prompt.CanPasteLine("dotnet build"));

        Output("\r\n" + @"PS C:\Code> " + pastingPromptEnd);

        Assert.True(prompt.CanPasteLine("dotnet build"));
    }
}
