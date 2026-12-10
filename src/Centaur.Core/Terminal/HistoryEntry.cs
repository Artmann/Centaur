namespace Centaur.Core.Terminal;

public sealed record HistoryEntry(string Command, string? Directory, int Count, DateTime LastUsed);

public sealed class HistoryDocument
{
    public List<HistoryEntry> Entries { get; set; } = [];
    public bool ImportedPowerShellHistory { get; set; }
}
