using System.Runtime.InteropServices;

namespace Centaur.Tests;

/// <summary>Finds a process's direct children through a Toolhelp snapshot.</summary>
static class ChildProcesses
{
    public static IReadOnlyList<int> Of(int parentId, string exeName)
    {
        var found = new List<int>();
        var snapshot = CreateToolhelp32Snapshot(0x2, 0);
        if (snapshot == new IntPtr(-1))
        {
            return found;
        }

        try
        {
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            for (
                var ok = Process32First(snapshot, ref entry);
                ok;
                ok = Process32Next(snapshot, ref entry)
            )
            {
                if (
                    entry.ParentProcessId == parentId
                    && string.Equals(entry.ExeFile, exeName, StringComparison.OrdinalIgnoreCase)
                )
                {
                    found.Add((int)entry.ProcessId);
                }
            }
        }
        finally
        {
            CloseHandle(snapshot);
        }
        return found;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessEntry
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool Process32First(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CloseHandle(IntPtr handle);
}
