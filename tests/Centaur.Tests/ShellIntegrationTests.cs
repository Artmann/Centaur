using System.Diagnostics;
using System.Text;
using Centaur.App;
using Centaur.Core.Pty;
using Centaur.Core.Terminal;
using Centaur.Pty.Windows;
using Xunit;

namespace Centaur.Tests;

public class ShellIntegrationTests : TempDirectory
{
    [Theory]
    [InlineData("powershell.exe")]
    [InlineData("powershell")]
    [InlineData("pwsh")]
    [InlineData("PWSH.EXE")]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe")]
    [InlineData("\"C:\\Program Files\\PowerShell\\7\\pwsh.exe\"")]
    [InlineData("  pwsh.exe  ")]
    public void ArgumentsFor_RecognisesBarePowerShell(string command)
    {
        var arguments = ShellIntegration.ArgumentsFor(command);

        Assert.NotNull(arguments);
        Assert.Equal(3, arguments.Length);
        Assert.Equal("-NoExit", arguments[0]);
        Assert.Equal("-EncodedCommand", arguments[1]);
    }

    [Theory]
    [InlineData("cmd.exe")]
    [InlineData("pwsh -NoLogo")]
    [InlineData("bash")]
    [InlineData("wsl.exe")]
    [InlineData("\"C:\\Program Files\\PowerShell\\7\\pwsh.exe\" -NoLogo")]
    [InlineData(@"pwsh -File C:\scripts\pwsh.exe")]
    [InlineData("mypwsh.exe")]
    public void ArgumentsFor_LeavesOthersAlone(string command)
    {
        Assert.Null(ShellIntegration.ArgumentsFor(command));
    }

    [Fact]
    public void ArgumentsFor_DecodesBackToScript()
    {
        var arguments = ShellIntegration.ArgumentsFor("pwsh")!;

        var decoded = Encoding.Unicode.GetString(Convert.FromBase64String(arguments[2]));

        Assert.Equal(ShellIntegration.Script, decoded);
        Assert.Contains("function global:prompt", decoded, StringComparison.Ordinal);
    }

    [Fact]
    public void EncodedCommand_FitsCommandLine()
    {
        var arguments = ShellIntegration.ArgumentsFor("powershell.exe")!;

        var length = "powershell.exe".Length + arguments.Sum(a => a.Length + 1);

        Assert.True(length < 8000, $"command line is {length} chars");
    }

    [PowerShellFact]
    public async Task Integration_ReportsFolderAndPromptEnd_InStartingFolder()
    {
        await using var shell = await IntegratedShell.StartAsync(TempDir, ShellIntegration.Script);

        await shell.WaitFor(r => r.Contains("B"));

        Assert.Contains("7:" + TempDir, shell.Reports);
        Assert.True(
            shell.Reports.IndexOf("7:" + TempDir) < shell.Reports.IndexOf("B"),
            string.Join(" | ", shell.Reports)
        );
    }

    [PowerShellFact]
    public async Task Integration_ReportsFolder_WithSpacesAndAccents()
    {
        var folder = Path.Combine(TempDir, "My Kod Åsa 100%");
        Directory.CreateDirectory(folder);
        await using var shell = await IntegratedShell.StartAsync(folder, ShellIntegration.Script);

        await shell.WaitFor(r => r.Contains("B"));

        Assert.Contains("7:" + folder, shell.Reports);
    }

    [PowerShellFact]
    public async Task Integration_ReportsCommand_ThenNewFolder()
    {
        var sub = Path.Combine(TempDir, "sub");
        Directory.CreateDirectory(sub);
        await using var shell = await IntegratedShell.StartAsync(TempDir, ShellIntegration.Script);
        await shell.WaitFor(r => r.Contains("B"));

        await shell.Write("cd sub\r");
        await shell.WaitFor(r => r.Contains("7:" + sub));

        var reports = shell.Reports;
        var command = reports.IndexOf("E:cd sub");
        Assert.True(command >= 0, string.Join(" | ", reports));
        Assert.True(command < reports.IndexOf("7:" + sub), string.Join(" | ", reports));
    }

    /// <summary>An empty Enter and a Ctrl+C both bring a new prompt without adding to history,
    /// so neither may repeat the previous command's report. Each input yields one prompt.</summary>
    [PowerShellTheory]
    [InlineData("\r", "\r")]
    [InlineData("abc\x03")]
    public async Task Integration_PromptWithoutCommand_DoesNotReReport(params string[] inputs)
    {
        await using var shell = await IntegratedShell.StartAsync(TempDir, ShellIntegration.Script);
        await shell.WaitFor(r => r.Count(x => x == "B") == 1);

        await shell.Write("echo hi\r");
        await shell.WaitFor(r => r.Count(x => x == "B") == 2);
        for (var i = 0; i < inputs.Length; i++)
        {
            await shell.Write(inputs[i]);
            var prompts = i + 3;
            await shell.WaitFor(r => r.Count(x => x == "B") == prompts);
        }

        var commands = shell.Reports.Where(x => x.StartsWith("E:", StringComparison.Ordinal));
        Assert.Equal(["E:echo hi"], commands);
    }

    [PowerShellFact]
    public async Task Integration_EscapesCommandLine()
    {
        await using var shell = await IntegratedShell.StartAsync(TempDir, ShellIntegration.Script);
        await shell.WaitFor(r => r.Contains("B"));

        await shell.Write("echo 'a;b' 'c\\d'\r");
        await shell.WaitFor(r => r.Any(x => x.StartsWith("E:", StringComparison.Ordinal)));

        Assert.Contains("E:echo 'a;b' 'c\\d'", shell.Reports);
    }

    /// <summary>PSReadLine keeps a line its AddToHistoryHandler rejects out of its history file
    /// - by default, lines that look like they hold a secret. Centaur must not save them either.
    /// The handler may answer with a bool or an AddToHistoryOption.</summary>
    [PowerShellTheory]
    [InlineData("$l -notmatch 'secret'")]
    [InlineData("if ($l -match 'secret') { 'MemoryOnly' } else { 'MemoryAndFile' }")]
    public async Task Integration_RespectsAddToHistoryHandler(string handlerBody)
    {
        await using var shell = await IntegratedShell.StartAsync(TempDir, ShellIntegration.Script);
        await shell.WaitFor(r => r.Count(x => x == "B") == 1);

        await shell.Write(
            "Set-PSReadLineOption -AddToHistoryHandler { param($l) " + handlerBody + " }\r"
        );
        await shell.WaitFor(r => r.Count(x => x == "B") == 2);
        await shell.Write("echo secret1\r");
        await shell.WaitFor(r => r.Count(x => x == "B") == 3);
        await shell.Write("echo visible\r");
        await shell.WaitFor(r => r.Contains("E:echo visible"));

        var reports = shell.Reports;
        Assert.DoesNotContain("E:echo secret1", reports);
        Assert.Contains(reports, x => x.StartsWith("7:", StringComparison.Ordinal));
    }

    [PowerShellFact]
    public async Task Integration_KeepsUserPrompt()
    {
        var script = "function prompt { 'MINE> ' }\n" + ShellIntegration.Script;
        await using var shell = await IntegratedShell.StartAsync(TempDir, script);

        await shell.WaitFor(r => r.Contains("B"));

        // The row is read with trailing blanks trimmed, so the prompt's own space goes too.
        Assert.EndsWith("MINE>", shell.PromptLines[0], StringComparison.Ordinal);
    }

    /// <summary>Prompts like oh-my-posh colour themselves by <c>$?</c> and show
    /// <c>$LASTEXITCODE</c>, so the wrapper must hand both through to the user's prompt.</summary>
    [PowerShellFact]
    public async Task Integration_UserPromptSeesFailure()
    {
        var script =
            "function prompt { \"ok=$? code=$LASTEXITCODE> \" }\n" + ShellIntegration.Script;
        await using var shell = await IntegratedShell.StartAsync(TempDir, script);
        await shell.WaitFor(r => r.Contains("B"));

        await shell.Write("cmd /c exit 3\r");
        await shell.WaitFor(r => r.Count(x => x == "B") == 2);

        Assert.EndsWith("ok=False code=3>", shell.PromptLines[1], StringComparison.Ordinal);
    }

    /// <summary>Under strict mode an unset <c>$LASTEXITCODE</c> (no native command run yet)
    /// throws on read, which would take the whole wrapped prompt down with it.</summary>
    [PowerShellFact]
    public async Task Integration_WorksUnderStrictMode()
    {
        var script =
            "Set-StrictMode -Version Latest\nfunction prompt { 'MINE> ' }\n"
            + ShellIntegration.Script;
        await using var shell = await IntegratedShell.StartAsync(TempDir, script);

        await shell.WaitFor(r => r.Contains("B"));

        Assert.Contains("7:" + TempDir, shell.Reports);
        Assert.EndsWith("MINE>", shell.PromptLines[0], StringComparison.Ordinal);
    }

    [PowerShellFact]
    public async Task Integration_ThrowingUserPrompt_StillMarksPrompt()
    {
        var script = "function prompt { throw 'boom' }\n" + ShellIntegration.Script;
        await using var shell = await IntegratedShell.StartAsync(TempDir, script);

        await shell.WaitFor(r => r.Contains("B"));

        Assert.Contains("7:" + TempDir, shell.Reports);
        Assert.EndsWith(">", shell.PromptLines[0], StringComparison.Ordinal);
    }

    /// <summary>5.1 ships PSReadLine 2.0, which has no PredictionSource: turning prediction off
    /// must be skipped there, not leave an error behind in the user's fresh shell.</summary>
    [PowerShellFact]
    public async Task Integration_StartsWithoutErrors()
    {
        await using var shell = await IntegratedShell.StartAsync(TempDir, ShellIntegration.Script);
        await shell.WaitFor(r => r.Contains("B"));

        await shell.Write("echo \"errors=$($Error.Count)\"\r");
        await shell.WaitFor(r => r.Count(x => x == "B") == 2);

        Assert.Contains("errors=0", shell.ScreenText(), StringComparison.Ordinal);
    }

    [PowerShellFact]
    public async Task Integration_KeepsLastExitCode()
    {
        await using var shell = await IntegratedShell.StartAsync(TempDir, ShellIntegration.Script);
        await shell.WaitFor(r => r.Contains("B"));

        await shell.Write("cmd /c exit 3\r");
        await shell.WaitFor(r => r.Count(x => x == "B") == 2);
        await shell.Write("echo \"code=$LASTEXITCODE\"\r");
        await shell.WaitFor(r => r.Count(x => x == "B") == 3);

        Assert.Equal(3, shell.PromptExitCodes[1]);
        Assert.Contains("code=3", shell.ScreenText(), StringComparison.Ordinal);
    }

    sealed class PowerShellTheoryAttribute : TheoryAttribute
    {
        public PowerShellTheoryAttribute()
        {
            if (!File.Exists(IntegratedShell.WindowsPowerShell))
            {
                Skip = "Windows PowerShell 5.1 is not installed";
            }
        }
    }

    /// <summary>Skips on machines without Windows PowerShell 5.1.</summary>
    sealed class PowerShellFactAttribute : FactAttribute
    {
        public PowerShellFactAttribute()
        {
            if (!File.Exists(IntegratedShell.WindowsPowerShell))
            {
                Skip = "Windows PowerShell 5.1 is not installed";
            }
        }
    }

    /// <summary>
    /// A real Windows PowerShell under ConPTY, started with the integration script and its
    /// output fed through a <see cref="VtParser"/>. Reports collects the shell-integration events
    /// in order: "7:path", "E:command" and "B". Disposing kills only the process it started.
    /// </summary>
    sealed class IntegratedShell : IAsyncDisposable
    {
        public static readonly string WindowsPowerShell = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"WindowsPowerShell\v1.0\powershell.exe"
        );

        readonly ConPtyConnection pty;
        readonly ScreenBuffer buffer;
        readonly VtParser parser;
        readonly List<string> reports = [];
        readonly List<string> promptLines = [];
        readonly List<int?> promptExitCodes = [];
        readonly StringBuilder raw = new();
        readonly Task pump;
        readonly CancellationTokenSource stop = new();

        IntegratedShell(ConPtyConnection pty)
        {
            this.pty = pty;
            var theme = CatppuccinThemes.Macchiato;
            buffer = new ScreenBuffer(120, 30, theme);
            parser = new VtParser(buffer, theme);
            parser.Reports.Respond += bytes => _ = Write(bytes);
            parser.Osc.WorkingDirectoryReported += path => reports.Add("7:" + path);
            parser.Osc.CommandReported += command => reports.Add("E:" + command);
            parser.Osc.PromptEnded += () =>
            {
                promptLines.Add(RowText(buffer.cursorY));
                promptExitCodes.Add(parser.Osc.LastExitCode);
                reports.Add("B");
            };
            pump = Task.Run(Pump);
        }

        public static async Task<IntegratedShell> StartAsync(string directory, string script)
        {
            // -NoProfile keeps the developer's own profile out of the test. Centaur itself never
            // passes it: a user's profile must load before the script wraps its prompt.
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var options = new PtyOptions(
                executable: WindowsPowerShell,
                arguments: ["-NoProfile", "-NoExit", "-EncodedCommand", encoded],
                workingDirectory: directory,
                columns: 120,
                rows: 30
            );
            return new IntegratedShell(await ConPtyConnection.CreateAsync(options));
        }

        public List<string> Reports
        {
            get
            {
                lock (parser)
                {
                    return [.. reports];
                }
            }
        }

        public List<string> PromptLines
        {
            get
            {
                lock (parser)
                {
                    return [.. promptLines];
                }
            }
        }

        /// <summary>The exit code 133;D carried with each prompt, in order.</summary>
        public List<int?> PromptExitCodes
        {
            get
            {
                lock (parser)
                {
                    return [.. promptExitCodes];
                }
            }
        }

        public string ScreenText()
        {
            lock (parser)
            {
                return string.Join("\n", Enumerable.Range(0, buffer.rows).Select(RowText));
            }
        }

        public Task Write(string text) => Write(Encoding.UTF8.GetBytes(text));

        async Task Write(byte[] data)
        {
            await pty.Input.WriteAsync(data);
            await pty.Input.FlushAsync();
        }

        public async Task WaitFor(Func<List<string>, bool> condition)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            while (!condition(Reports))
            {
                if (DateTime.UtcNow > deadline)
                {
                    Assert.Fail(
                        "Timed out. Reports: "
                            + string.Join(" | ", Reports)
                            + "\nScreen:\n"
                            + ScreenText()
                            + "\nRaw:\n"
                            + raw.ToString().Replace("\x1b", "<ESC>").Replace("\a", "<BEL>")
                    );
                }
                await Task.Delay(50);
            }
        }

        string RowText(int y)
        {
            var row = buffer.GetRow(y);
            var text = new StringBuilder(row.Length);
            foreach (var cell in row)
            {
                text.Append(cell.character);
            }
            return text.ToString().TrimEnd();
        }

        async Task Pump()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var result = await pty.Output.ReadAsync(stop.Token);
                    foreach (var segment in result.Buffer)
                    {
                        lock (parser)
                        {
                            raw.Append(Encoding.UTF8.GetString(segment.Span));
                        }
                    }
                    foreach (var segment in result.Buffer)
                    {
                        lock (parser)
                        {
                            parser.Process(segment.Span);
                        }
                    }
                    pty.Output.AdvanceTo(result.Buffer.End);
                    if (result.IsCompleted)
                    {
                        return;
                    }
                }
            }
            catch (OperationCanceledException) { }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                using var process = Process.GetProcessById(pty.ProcessId);
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // Already gone.
            }
            await stop.CancelAsync();
            await pump;
            await pty.DisposeAsync();
            stop.Dispose();
        }
    }
}
