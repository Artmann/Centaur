using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Centaur.Core.Terminal;
using Microsoft.Win32.SafeHandles;

namespace Centaur.Pty.Windows;

/// <summary>One PowerShell history lock that a thread holds right now, and who holds it.</summary>
public readonly record struct HeldHistoryLock(string LockName, HistoryLockHolder Holder);

/// <summary>
/// Asks Windows who holds PowerShell's history locks. PSReadLine names its lock
/// <c>PSReadLineHistoryFile_</c> plus a hash of the history path, and that hash changed between
/// 2.0 and 2.4, so rather than recompute it the probe lists this session's named objects and
/// takes every mutex with the prefix. Its owner comes from <c>NtQueryMutant</c>.
/// </summary>
public static class HistoryLockProbe
{
    const string LockPrefix = "PSReadLineHistoryFile_";
    const int BufferSize = 4096;

    public static IReadOnlyList<HeldHistoryLock> Holders()
    {
        var held = new List<HeldHistoryLock>();
        foreach (var name in LockNames())
        {
            var owner = OwnerOf(name);
            if (owner != 0)
            {
                held.Add(new HeldHistoryLock(name, Describe(owner)));
            }
        }
        return held;
    }

    static List<string> LockNames()
    {
        var names = new List<string>();
        using var directory = OpenSessionObjects();
        // Native memory, because each entry's strings point back into the buffer itself.
        var buffer = Marshal.AllocHGlobal(BufferSize);
        try
        {
            uint context = 0;
            var first = true;
            while (
                Native.NtQueryDirectoryObject(
                    directory,
                    buffer,
                    BufferSize,
                    returnSingleEntry: true,
                    restartScan: first,
                    ref context,
                    out _
                ) == 0
            )
            {
                first = false;
                var (name, type) = ReadEntry(buffer);
                if (type == "Mutant" && name.StartsWith(LockPrefix, StringComparison.Ordinal))
                {
                    names.Add(name);
                }
            }
            return names;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Unqualified names - the ones PSReadLine creates - live in the session's own
    /// directory; session 0 has the global one.</summary>
    static SafeFileHandle OpenSessionObjects()
    {
        Native.ProcessIdToSessionId(Environment.ProcessId, out var session);
        var path = session == 0 ? @"\BaseNamedObjects" : $@"\Sessions\{session}\BaseNamedObjects";
        var status = Native.OpenDirectory(path, out var directory);
        if (status != 0)
        {
            throw new Win32Exception(
                $"Could not list named objects in {path} (NTSTATUS 0x{status:X8})"
            );
        }
        return directory;
    }

    /// <summary>The buffer holds one OBJECT_DIRECTORY_INFORMATION: two UNICODE_STRINGs whose
    /// text sits later in the same buffer.</summary>
    static unsafe (string Name, string Type) ReadEntry(IntPtr buffer)
    {
        var strings = (Native.UnicodeString*)buffer;
        return (strings[0].Read(), strings[1].Read());
    }

    /// <summary>The id of the process whose thread owns the mutex, or 0 when no thread does or
    /// the mutex is gone.</summary>
    static int OwnerOf(string name)
    {
        using var mutex = Native.OpenMutex(Native.MutantQueryState, false, name);
        if (mutex.IsInvalid)
        {
            return 0;
        }

        var status = Native.NtQueryMutant(
            mutex,
            Native.MutantOwnerInformation,
            out var owner,
            Marshal.SizeOf<Native.ClientId>(),
            out _
        );
        return status == 0 ? (int)owner.UniqueProcess.ToInt64() : 0;
    }

    static HistoryLockHolder Describe(int processId)
    {
        var name = "an unknown process";
        DateTime? started = null;
        try
        {
            using var process = Process.GetProcessById(processId);
            name = process.ProcessName + ".exe";
            started = process.StartTime;
        }
        catch (Exception ex) when (ex is ArgumentException or Win32Exception)
        {
            // Exited since, or another user's: the PID alone still tells the user what to close.
        }
        return new HistoryLockHolder(
            processId,
            name,
            started,
            ParentOf(processId) == Environment.ProcessId
        );
    }

    static int ParentOf(int processId)
    {
        using var process = Native.OpenProcess(
            Native.ProcessQueryLimitedInformation,
            false,
            processId
        );
        if (process.IsInvalid)
        {
            return 0;
        }

        var status = Native.NtQueryInformationProcess(
            process,
            0,
            out var info,
            Marshal.SizeOf<Native.ProcessBasicInformation>(),
            out _
        );
        return status == 0 ? (int)info.InheritedFromUniqueProcessId.ToInt64() : 0;
    }

    static class Native
    {
        public const uint MutantQueryState = 0x0001;
        public const int MutantOwnerInformation = 1;
        public const uint ProcessQueryLimitedInformation = 0x1000;
        const uint DirectoryQuery = 0x0001;
        const uint CaseInsensitive = 0x40;

        [StructLayout(LayoutKind.Sequential)]
        public struct UnicodeString
        {
            public ushort Length;
            public ushort MaximumLength;
            public IntPtr Buffer;

            public readonly string Read() =>
                Buffer == IntPtr.Zero ? "" : Marshal.PtrToStringUni(Buffer, Length / 2);
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ClientId
        {
            public IntPtr UniqueProcess;
            public IntPtr UniqueThread;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ProcessBasicInformation
        {
            public IntPtr ExitStatus;
            public IntPtr PebBaseAddress;
            public IntPtr AffinityMask;
            public IntPtr BasePriority;
            public IntPtr UniqueProcessId;
            public IntPtr InheritedFromUniqueProcessId;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ObjectAttributes
        {
            public int Length;
            public IntPtr RootDirectory;
            public IntPtr ObjectName;
            public uint Attributes;
            public IntPtr SecurityDescriptor;
            public IntPtr SecurityQualityOfService;
        }

        public static unsafe int OpenDirectory(string path, out SafeFileHandle directory)
        {
            fixed (char* text = path)
            {
                var name = new UnicodeString
                {
                    Length = (ushort)(path.Length * 2),
                    MaximumLength = (ushort)(path.Length * 2),
                    Buffer = (IntPtr)text,
                };
                var attributes = new ObjectAttributes
                {
                    Length = sizeof(ObjectAttributes),
                    ObjectName = (IntPtr)(&name),
                    Attributes = CaseInsensitive,
                };
                return NtOpenDirectoryObject(out directory, DirectoryQuery, ref attributes);
            }
        }

        [DllImport("ntdll.dll")]
        static extern int NtOpenDirectoryObject(
            out SafeFileHandle directoryHandle,
            uint desiredAccess,
            ref ObjectAttributes objectAttributes
        );

        [DllImport("ntdll.dll")]
        public static extern int NtQueryDirectoryObject(
            SafeFileHandle directoryHandle,
            IntPtr buffer,
            int length,
            [MarshalAs(UnmanagedType.U1)] bool returnSingleEntry,
            [MarshalAs(UnmanagedType.U1)] bool restartScan,
            ref uint context,
            out uint returnLength
        );

        [DllImport("ntdll.dll")]
        public static extern int NtQueryMutant(
            SafeWaitHandle mutantHandle,
            int informationClass,
            out ClientId information,
            int length,
            out int returnLength
        );

        [DllImport("ntdll.dll")]
        public static extern int NtQueryInformationProcess(
            SafeProcessHandle processHandle,
            int informationClass,
            out ProcessBasicInformation information,
            int length,
            out int returnLength
        );

        [DllImport(
            "kernel32.dll",
            SetLastError = true,
            CharSet = CharSet.Unicode,
            EntryPoint = "OpenMutexW"
        )]
        public static extern SafeWaitHandle OpenMutex(
            uint desiredAccess,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
            string name
        );

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern SafeProcessHandle OpenProcess(
            uint desiredAccess,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
            int processId
        );

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ProcessIdToSessionId(int processId, out int sessionId);
    }
}
