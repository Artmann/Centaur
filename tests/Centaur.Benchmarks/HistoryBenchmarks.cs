using BenchmarkDotNet.Attributes;
using Centaur.Core.Terminal;

namespace Centaur.Benchmarks;

/// <summary>
/// What a keystroke at the prompt costs: the ghost asks for one suggestion, an open list for
/// eight, and an empty prompt ranks the whole history for the pane's folder.
/// </summary>
[MemoryDiagnoser]
public class HistorySuggestBenchmarks
{
    CommandHistory history = null!;
    string folder = null!;

    [GlobalSetup]
    public void Setup()
    {
        history = HistoryFixture.Build();
        folder = HistoryFixture.Folders[3] + "\\deeper\\still";
    }

    [Benchmark]
    public IReadOnlyList<string> GhostForTypedPrefix() => history.Suggest("git c", folder, 1);

    [Benchmark]
    public IReadOnlyList<string> ListForTypedPrefix() => history.Suggest("git c", folder, 8);

    [Benchmark]
    public IReadOnlyList<string> GhostForOneLetter() => history.Suggest("g", folder, 1);

    [Benchmark]
    public IReadOnlyList<string> GhostAtEmptyPrompt() => history.Suggest("", folder, 1);
}

/// <summary>What running a command costs: recording it and writing the history file.</summary>
[MemoryDiagnoser]
public class HistoryRecordBenchmarks
{
    CommandHistory history = null!;
    string path = null!;
    int next;

    [GlobalSetup]
    public void Setup()
    {
        path = Path.Combine(Path.GetTempPath(), $"centaur-bench-{Guid.NewGuid():N}.json");
        history = HistoryFixture.Build(path);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        File.Delete(path);
        File.Delete(path + ".tmp");
    }

    [Benchmark]
    public void RecordRepeatedCommand() => history.Record("git status", HistoryFixture.Folders[0]);

    // At the cap a new command evicts the weakest entry.
    [Benchmark]
    public void RecordNewCommandAtCap() =>
        history.Record($"echo unique-{next++}", HistoryFixture.Folders[1]);

    [Benchmark]
    public void SaveFullHistory() => history.Save();
}

/// <summary>What Ctrl+R costs: opening it on the whole history, then each keystroke's filter.</summary>
[MemoryDiagnoser]
public class ReverseSearchBenchmarks
{
    CommandHistory history = null!;
    IReadOnlyList<string> commands = null!;
    readonly ReverseSearchState state = new();

    [GlobalSetup]
    public void Setup()
    {
        history = HistoryFixture.Build();
        commands = history.GetAll();
    }

    [Benchmark]
    public IReadOnlyList<string> GatherCommandsOnOpen() => history.GetAll();

    [Benchmark]
    public void ListEverythingOnOpen() => state.UpdateQuery(commands, "");

    [Benchmark]
    public void FilterOneLetter() => state.UpdateQuery(commands, "g");

    [Benchmark]
    public void FilterPhrase() => state.UpdateQuery(commands, "gitcommit");
}
