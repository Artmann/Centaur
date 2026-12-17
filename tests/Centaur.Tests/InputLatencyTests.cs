using System.Diagnostics.Metrics;
using Centaur.Core.Diagnostics;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// The time from a key reaching the shell to the shell answering, and to that answer being on
/// screen. The clock is moved by hand, so "the shell took a second" is a call, not a wait.
/// </summary>
public class InputLatencyTests : IDisposable
{
    readonly Meter meter = new("Centaur.Test." + Guid.NewGuid());
    readonly ManualClock clock = new();
    readonly MetricsRecorder recorder;
    readonly InputLatency latency;

    public InputLatencyTests()
    {
        recorder = new MetricsRecorder(meter.Name);
        latency = new InputLatency(
            meter.CreateHistogram<double>("echo", "ms"),
            meter.CreateHistogram<double>("frame", "ms"),
            clock
        );
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        recorder.Dispose();
        meter.Dispose();
    }

    MetricSeries Only(string name) => Assert.Single(recorder.Collect(), s => s.Name == name);

    [Fact]
    public void Echo_IsTheTimeFromKeyToFirstOutput()
    {
        latency.KeySent("up");
        clock.Advance(1037);
        latency.OutputArrived();

        var echo = Only("echo");
        Assert.Equal(1037, echo.Sum, 3);
        Assert.Equal("up", echo.Tags["key"]);
    }

    [Fact]
    public void Frame_IsTheTimeFromKeyToTheFirstFrameAfterTheEcho()
    {
        latency.KeySent("text");
        clock.Advance(15);
        latency.OutputArrived();
        clock.Advance(4);
        latency.FrameRendered();

        Assert.Equal(19, Only("frame").Sum, 3);
    }

    [Fact]
    public void FrameBeforeTheEcho_IsNotTheKeysFrame()
    {
        latency.KeySent("text");
        clock.Advance(2);
        latency.FrameRendered();
        clock.Advance(10);
        latency.OutputArrived();
        clock.Advance(5);
        latency.FrameRendered();

        Assert.Equal(17, Only("frame").Sum, 3);
    }

    [Fact]
    public void OutputWithNoKeyPending_RecordsNothing()
    {
        latency.OutputArrived();
        latency.FrameRendered();

        Assert.Empty(recorder.Collect());
    }

    [Fact]
    public void KeysTypedBeforeTheEcho_AreTimedFromTheFirst()
    {
        latency.KeySent("up");
        clock.Advance(500);
        latency.KeySent("text");
        clock.Advance(500);
        latency.OutputArrived();

        var echo = Only("echo");
        Assert.Equal(1, echo.Count);
        Assert.Equal(1000, echo.Sum, 3);
        Assert.Equal("up", echo.Tags["key"]);
    }

    [Fact]
    public void EachAnsweredKey_IsASample()
    {
        latency.KeySent("text");
        clock.Advance(10);
        latency.OutputArrived();
        latency.KeySent("text");
        clock.Advance(20);
        latency.OutputArrived();

        var echo = Only("echo");
        Assert.Equal(2, echo.Count);
        Assert.Equal(30, echo.Sum, 3);
    }

    [Fact]
    public void AKeyTheShellNeverAnswered_IsDroppedRatherThanTimedAgainstLaterOutput()
    {
        latency.KeySent("up");
        clock.Advance(InputLatency.GiveUpAfter.TotalMilliseconds + 1);
        latency.OutputArrived();

        Assert.Empty(recorder.Collect());
    }

    [Fact]
    public void AfterGivingUp_TheNextKeyIsTimed()
    {
        latency.KeySent("up");
        clock.Advance(InputLatency.GiveUpAfter.TotalMilliseconds + 1);
        latency.KeySent("text");
        clock.Advance(12);
        latency.OutputArrived();

        var echo = Only("echo");
        Assert.Equal(12, echo.Sum, 3);
        Assert.Equal("text", echo.Tags["key"]);
    }

    [Fact]
    public void Answered_ReportsTheKeyAndHowLongItsAnswerTook()
    {
        var answers = new List<(string Key, TimeSpan Took)>();
        latency.Answered += (key, took) => answers.Add((key, took));

        latency.KeySent("up");
        clock.Advance(1004);
        latency.OutputArrived();

        var answer = Assert.Single(answers);
        Assert.Equal("up", answer.Key);
        Assert.Equal(1004, answer.Took.TotalMilliseconds, 3);
    }

    [Fact]
    public void Answered_IsNotRaisedForAKeyThatWasGivenUpOn()
    {
        var answers = 0;
        latency.Answered += (_, _) => answers++;

        latency.KeySent("up");
        clock.Advance(InputLatency.GiveUpAfter.TotalMilliseconds + 1);
        latency.OutputArrived();

        Assert.Equal(0, answers);
    }

    sealed class ManualClock : TimeProvider
    {
        long ticks;

        public override long TimestampFrequency => 1_000_000;

        public override long GetTimestamp() => ticks;

        public void Advance(double milliseconds) => ticks += (long)(milliseconds * 1000);
    }
}
