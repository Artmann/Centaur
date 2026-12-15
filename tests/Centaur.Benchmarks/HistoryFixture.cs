using Centaur.Core.Terminal;

namespace Centaur.Benchmarks;

/// <summary>
/// A full history - the 5000-entry cap - shaped like a real one: a few hundred distinct
/// commands, each run in a handful of folders, with git and dotnet crowding the common
/// prefixes the way they do on a developer's machine. Seeded, so every run ranks the same data.
/// </summary>
static class HistoryFixture
{
    public const int Size = 5000;

    static readonly string[] stems =
    [
        "git status",
        "git diff",
        "git log --oneline -20",
        "git commit -m \"fix {0}\"",
        "git checkout feat/branch-{0}",
        "git push origin feat/branch-{0}",
        "dotnet build",
        "dotnet test --filter Name~Case{0}",
        "dotnet run --project src/App{0}",
        "npm run dev",
        "npm install package-{0}",
        "cd C:\\Users\\dev\\Code\\project-{0}",
        "code .",
        "ls -la",
        "docker compose up service-{0}",
        "kubectl get pods -n namespace-{0}",
        "Get-ChildItem -Recurse -Filter *.{0}",
        "python -m pytest tests/test_{0}.py",
    ];

    public static readonly string[] Folders = Enumerable
        .Range(0, 60)
        .Select(i =>
            $"C:\\Users\\dev\\Code\\project-{i}" + (i % 3 == 0 ? $"\\src\\module-{i}" : "")
        )
        .ToArray();

    public static CommandHistory Build(string? filePath = null)
    {
        var random = new Random(42);
        var now = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var clockTime = now.AddDays(-120);
        var history = new CommandHistory(filePath, clock: () => clockTime);

        var seen = 0;
        while (history.Entries.Count < Size && seen < Size * 4)
        {
            var stem = stems[random.Next(stems.Length)];
            var command = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                stem,
                random.Next(400)
            );
            history.Record(command, Folders[random.Next(Folders.Length)]);
            clockTime = clockTime.AddMinutes(random.Next(1, 40));
            seen++;
        }

        clockTime = now;
        return history;
    }
}
