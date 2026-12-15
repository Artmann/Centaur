using System.Diagnostics.Metrics;
using Centaur.App;
using Centaur.Core.Diagnostics;
using Centaur.Core.Hosting;
using Xunit;

namespace Centaur.Tests;

public class MetricsExtensionTests : TempDirectory
{
    readonly Meter meter = new("Centaur.Test." + Guid.NewGuid());
    readonly RecordingNotifications notifications = new();

    MetricsExtension Create(string? directory = null) =>
        new(notifications, new MetricsLog(directory ?? TempDir), meter.Name);

    [Fact]
    public async Task Flush_WritesWhatWasMeasured()
    {
        await using var extension = Create();
        meter.CreateHistogram<double>("centaur.input.echo", "ms").Record(1037);

        extension.Flush();

        var entry = Assert.Single(new MetricsLog(TempDir).Read(DateTimeOffset.Now.AddDays(-1)));
        Assert.Equal(1037, entry.Series.Max);
    }

    [Fact]
    public async Task Dispose_WritesTheLastInterval()
    {
        var extension = Create();
        meter.CreateHistogram<double>("centaur.test", "ms").Record(5);

        await extension.DisposeAsync();

        Assert.Single(new MetricsLog(TempDir).Read(DateTimeOffset.Now.AddDays(-1)));
    }

    [Fact]
    public async Task Activate_DeletesDaysPastTheRetention()
    {
        var old = Path.Combine(TempDir, "metrics-20000101.jsonl");
        File.WriteAllText(old, "");
        await using var extension = Create();

        await extension.ActivateAsync(new ExtensionHost());

        Assert.False(File.Exists(old));
    }

    [Fact]
    public async Task AFolderThatCannotBeWritten_IsReportedOnceUntilItRecovers()
    {
        var blocked = TempFile("not-a-folder");
        File.WriteAllText(blocked, "");
        await using var extension = Create(blocked);
        var histogram = meter.CreateHistogram<double>("centaur.test", "ms");

        histogram.Record(1);
        extension.Flush();
        histogram.Record(1);
        extension.Flush();

        var shown = Assert.Single(notifications.Shown);
        Assert.Equal(NotificationSeverity.Warning, shown.Severity);
        Assert.Contains(blocked, shown.Message);
    }
}
