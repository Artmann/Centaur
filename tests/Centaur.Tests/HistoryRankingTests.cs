using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

public class HistoryRankingTests
{
    static readonly DateTime now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    static HistoryEntry entry(
        string command,
        string? directory,
        int count = 1,
        double ageDays = 0
    ) => new(command, directory, count, now.AddDays(-ageDays));

    [Fact]
    public void Rank_CurrentFolderBeatsEverywhere_EvenWithLowerScore()
    {
        var entries = new[]
        {
            entry("git status", @"C:\Other", count: 50),
            entry("git stash", @"C:\Code\centaur", count: 1),
        };

        var ranked = HistoryRanking.Rank(entries, "git", @"C:\Code\centaur", now, 5);

        Assert.Equal(["git stash", "git status"], ranked);
    }

    [Fact]
    public void Rank_ParentFolderBeatsEverywhere_NearestParentFirst()
    {
        var entries = new[]
        {
            entry("claude", @"C:\Code", count: 20),
            entry("bump dev", @"C:\Code\centaur"),
            entry("elsewhere", @"D:\Other", count: 99),
        };

        var ranked = HistoryRanking.Rank(entries, "", @"C:\Code\centaur\src", now, 5);

        Assert.Equal(["bump dev", "claude"], ranked);
    }

    [Fact]
    public void Rank_WithinGroup_FrecencyOrders()
    {
        var entries = new[]
        {
            entry("a", @"C:\Code", count: 10, ageDays: 28),
            entry("b", @"C:\Code", count: 3),
        };

        var ranked = HistoryRanking.Rank(entries, "", @"C:\Code", now, 5);

        Assert.Equal(["b", "a"], ranked);
    }

    [Fact]
    public void Rank_EmptyInput_ExcludesEverywhere()
    {
        var entries = new[] { entry("a", null), entry("b", @"C:\Code\sibling") };

        Assert.Empty(HistoryRanking.Rank(entries, "", @"C:\Code\centaur", now, 5));
        Assert.Empty(HistoryRanking.Rank(entries, "  ", @"C:\Code\centaur", now, 5));
    }

    [Fact]
    public void Rank_TypedInput_FallsBackToEverywhere()
    {
        var entries = new[] { entry("git status", null), entry("git log", @"C:\Code\sibling") };

        var ranked = HistoryRanking.Rank(entries, "git", @"C:\Code\centaur", now, 5);

        Assert.Equal(2, ranked.Count);
    }

    [Fact]
    public void Rank_DuplicateAcrossGroups_AppearsOnceAtBest()
    {
        var entries = new[]
        {
            entry("git status", @"C:\Other", count: 50),
            entry("git status", @"C:\Code", count: 1),
            entry("git stash", @"C:\Code\centaur"),
        };

        var ranked = HistoryRanking.Rank(entries, "git", @"C:\Code\centaur", now, 5);

        Assert.Equal(["git stash", "git status"], ranked);
    }

    [Fact]
    public void Rank_ExactInput_IsNotSuggested()
    {
        var entries = new[] { entry("claude", @"C:\Code"), entry("claude --resume", @"C:\Code") };

        var ranked = HistoryRanking.Rank(entries, "claude", @"C:\Code", now, 5);

        Assert.Equal(["claude --resume"], ranked);
    }

    [Fact]
    public void Rank_PrefixIsCaseInsensitive()
    {
        var ranked = HistoryRanking.Rank([entry("Git Add .", null)], "git", null, now, 5);

        Assert.Equal(["Git Add ."], ranked);
    }

    [Fact]
    public void Rank_NotAChildByStringPrefix()
    {
        var entries = new[] { entry("x", @"C:\Code2") };

        Assert.Empty(HistoryRanking.Rank(entries, "", @"C:\Code", now, 5));
        Assert.Empty(HistoryRanking.Rank([entry("x", @"C:\Code")], "", @"C:\Code2", now, 5));
    }

    [Fact]
    public void Rank_DriveRoot_IsAncestorOfEverythingOnTheDrive()
    {
        var entries = new[] { entry("x", @"C:\"), entry("y", @"D:\") };

        Assert.Equal(["x"], HistoryRanking.Rank(entries, "", @"C:\Code\centaur", now, 5));
    }

    [Fact]
    public void Rank_NullDirectory_OnlyTypedInputFromEverywhere()
    {
        var entries = new[] { entry("git log", @"C:\Code") };

        Assert.Empty(HistoryRanking.Rank(entries, "", null, now, 5));
        Assert.Equal(["git log"], HistoryRanking.Rank(entries, "git", null, now, 5));
    }

    [Fact]
    public void Rank_RespectsLimit()
    {
        var entries = new[]
        {
            entry("a", @"C:\Code", count: 3),
            entry("b", @"C:\Code", count: 2),
            entry("c", @"C:\Code", count: 1),
        };

        Assert.Equal(["a", "b"], HistoryRanking.Rank(entries, "", @"C:\Code", now, 2));
        Assert.Empty(HistoryRanking.Rank(entries, "", @"C:\Code", now, 0));
    }
}
