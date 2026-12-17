namespace Centaur.Pty.Windows;

/// <summary>
/// The console host a pseudo console runs in. Windows' own conhost holds every screen update
/// until its 60 Hz render tick, so an echoed key or a recalled command reaches the terminal up
/// to 16 ms after the shell wrote it. The OpenConsole shipped beside the app, with the
/// conpty.dll that starts it, sends each update as it is written - about 1 ms.
///
/// Each console remembers the host that made it, because resizing or closing it through the
/// other one is undefined.
/// </summary>
sealed class ConsoleHost
{
    public static readonly ConsoleHost Inbox = new(
        bundled: false,
        NativeMethods.CreatePseudoConsole,
        NativeMethods.ResizePseudoConsole,
        NativeMethods.ClosePseudoConsole
    );

    public static readonly ConsoleHost Bundled = new(
        bundled: true,
        NativeMethods.ConptyCreatePseudoConsole,
        NativeMethods.ConptyResizePseudoConsole,
        NativeMethods.ConptyClosePseudoConsole
    );

    /// <summary>Set to <c>inbox</c> to run shells in Windows' own conhost, for comparing the
    /// two or working around a fault in the bundled one.</summary>
    public const string OverrideVariable = "CENTAUR_CONPTY";

    delegate int CreateCall(COORD size, IntPtr input, IntPtr output, int flags, out IntPtr console);

    readonly CreateCall create;
    readonly Func<IntPtr, COORD, int> resize;
    readonly Action<IntPtr> close;

    ConsoleHost(
        bool bundled,
        CreateCall create,
        Func<IntPtr, COORD, int> resize,
        Action<IntPtr> close
    )
    {
        IsBundled = bundled;
        this.create = create;
        this.resize = resize;
        this.close = close;
    }

    public bool IsBundled { get; }

    public int Resize(IntPtr console, COORD size) => resize(console, size);

    public void Close(IntPtr console) => close(console);

    /// <summary>
    /// Creates a pseudo console in the bundled host when it is there and works, otherwise in
    /// the inbox one. A bundled host that should have worked and did not is recorded in
    /// <see cref="BundledHostFallback"/>; asking for the inbox host is not a failure.
    /// </summary>
    public static int Create(
        COORD size,
        IntPtr input,
        IntPtr output,
        out IntPtr console,
        out ConsoleHost host
    )
    {
        if (BundledRequested())
        {
            var problem = MissingBundledFile();
            if (problem == null)
            {
                try
                {
                    var result = Bundled.create(size, input, output, 0, out console);
                    if (result == 0)
                    {
                        host = Bundled;
                        return result;
                    }
                    problem = $"it failed to start (0x{result:X8})";
                }
                catch (Exception ex)
                    when (ex
                            is DllNotFoundException
                                or EntryPointNotFoundException
                                or BadImageFormatException
                    )
                {
                    problem = $"conpty.dll could not be loaded: {ex.Message.TrimEnd('.', ' ')}";
                }
            }
            BundledHostFallback.Note(problem);
        }

        host = Inbox;
        return Inbox.create(size, input, output, 0, out console);
    }

    static bool BundledRequested() =>
        !string.Equals(
            Environment.GetEnvironmentVariable(OverrideVariable),
            "inbox",
            StringComparison.OrdinalIgnoreCase
        );

    // conpty.dll starts the system conhost without a word when OpenConsole.exe is not beside
    // it, which would look like success and still be slow - so both files are checked here.
    static string? MissingBundledFile()
    {
        foreach (var file in new[] { "conpty.dll", "OpenConsole.exe" })
        {
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, file)))
            {
                return $"{file} is missing from {AppContext.BaseDirectory.TrimEnd('\\')}";
            }
        }
        return null;
    }
}

/// <summary>A pseudo console with the host that made it, the only one that may resize or close
/// it. The default value holds no console, and closing it does nothing.</summary>
readonly record struct HostedConsole(IntPtr Handle, ConsoleHost Host)
{
    public bool IsOpen => Handle != IntPtr.Zero;

    public int Resize(COORD size) => Host.Resize(Handle, size);

    public void Close()
    {
        if (IsOpen)
        {
            Host.Close(Handle);
        }
    }
}

/// <summary>Why a shell started in Windows' own conhost instead of the bundled host. The cause
/// is the same for every pane - a file missing from the install - so it is told once per run.</summary>
public static class BundledHostFallback
{
    static string? reason;
    static int reported;

    /// <summary>The reason the bundled host was passed over, the first time it is asked after
    /// that happened; null before then and every time after.</summary>
    public static string? TakeUnreported()
    {
        var problem = Volatile.Read(ref reason);
        return problem != null && Interlocked.Exchange(ref reported, 1) == 0 ? problem : null;
    }

    internal static void Note(string problem) => Volatile.Write(ref reason, problem);
}
