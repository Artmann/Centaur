using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

public class BackgroundSaverTests
{
    [Fact]
    public void Request_SavesOffTheCallingThread()
    {
        var caller = Environment.CurrentManagedThreadId;
        var savedOn = -1;
        using var saved = new ManualResetEventSlim();
        var saver = new BackgroundSaver(
            () =>
            {
                savedOn = Environment.CurrentManagedThreadId;
                saved.Set();
            },
            _ => { }
        );

        // Wait on the save itself: Flush may run a save that has not started yet inline.
        saver.Request();
        Assert.True(saved.Wait(TimeSpan.FromSeconds(5)));
        Assert.NotEqual(caller, savedOn);
    }

    [Fact]
    public void Request_ReturnsBeforeASlowSaveFinishes()
    {
        using var release = new ManualResetEventSlim();
        var saver = new BackgroundSaver(() => release.Wait(), _ => { });

        var started = System.Diagnostics.Stopwatch.StartNew();
        saver.Request();
        var elapsed = started.Elapsed;
        release.Set();
        saver.Flush();

        Assert.True(elapsed < TimeSpan.FromSeconds(1), $"Request blocked for {elapsed}");
    }

    /// <summary>Requests that arrive while a save runs fold into one more save, which still
    /// sees everything they asked for, rather than queuing a write each.</summary>
    [Fact]
    public void RequestsDuringASave_CoalesceIntoOneMore()
    {
        using var inSave = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var saves = 0;
        var saver = new BackgroundSaver(
            () =>
            {
                if (Interlocked.Increment(ref saves) == 1)
                {
                    inSave.Set();
                    release.Wait();
                }
            },
            _ => { }
        );

        saver.Request();
        inSave.Wait();
        for (var i = 0; i < 10; i++)
        {
            saver.Request();
        }

        release.Set();
        saver.Flush();

        Assert.Equal(2, saves);
    }

    [Fact]
    public void Flush_WithNothingRequested_ReturnsAtOnce()
    {
        var saves = 0;
        var saver = new BackgroundSaver(() => saves++, _ => { });

        saver.Flush();

        Assert.Equal(0, saves);
    }

    [Fact]
    public void AFailingSave_IsReported_AndTheNextRequestStillSaves()
    {
        var errors = new List<Exception>();
        var attempts = 0;
        var saver = new BackgroundSaver(
            () =>
            {
                if (++attempts == 1)
                {
                    throw new IOException("disk full");
                }
            },
            ex =>
            {
                lock (errors)
                {
                    errors.Add(ex);
                }
            }
        );

        saver.Request();
        saver.Flush();
        saver.Request();
        saver.Flush();

        Assert.Equal("disk full", Assert.Single(errors).Message);
        Assert.Equal(2, attempts);
    }
}
