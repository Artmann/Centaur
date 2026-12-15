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
}
