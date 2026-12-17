using System.Diagnostics.Metrics;

namespace Centaur.Core.Diagnostics;

/// <summary>
/// How long one pane's shell takes to answer a key, and how long until that answer is on
/// screen. The first key still unanswered is the one timed: keys typed while waiting are part
/// of the same wait, and the user feels it from the first.
///
/// <see cref="KeySent"/> and <see cref="FrameRendered"/> come from the UI thread and
/// <see cref="OutputArrived"/> from the pty read thread, so the state sits behind a lock.
/// </summary>
public sealed class InputLatency(
    Histogram<double> echo,
    Histogram<double> frame,
    TimeProvider? clock = null
)
{
    /// <summary>A key with no output this long after it - Up with no history, a shortcut the
    /// shell ignores - produced none, and timing it against whatever comes next would record
    /// a delay that never happened.</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(5);

    readonly TimeProvider time = clock ?? TimeProvider.System;
    readonly Lock gate = new();
    Pending? unanswered;
    Pending? undrawn;

    readonly record struct Pending(long Since, string Key);

    /// <summary>Raised with the key's kind and how long the shell took to answer it, on the
    /// thread that delivered the answer - the pty read thread.</summary>
    public event Action<string, TimeSpan>? Answered;

    public void KeySent(string key)
    {
        var now = time.GetTimestamp();
        lock (gate)
        {
            if (unanswered is { } waiting && time.GetElapsedTime(waiting.Since, now) <= GiveUpAfter)
            {
                return;
            }
            unanswered = new Pending(now, key);
        }
    }

    public void OutputArrived()
    {
        var now = time.GetTimestamp();
        Pending answered;
        lock (gate)
        {
            if (unanswered is not { } waiting)
            {
                return;
            }
            unanswered = null;
            if (time.GetElapsedTime(waiting.Since, now) > GiveUpAfter)
            {
                return;
            }
            answered = waiting;
            undrawn = waiting;
        }

        Record(echo, answered, now);
        Answered?.Invoke(answered.Key, time.GetElapsedTime(answered.Since, now));
    }

    public void FrameRendered()
    {
        var now = time.GetTimestamp();
        Pending drawn;
        lock (gate)
        {
            if (undrawn is not { } waiting)
            {
                return;
            }
            undrawn = null;
            drawn = waiting;
        }

        Record(frame, drawn, now);
    }

    void Record(Histogram<double> histogram, Pending key, long now) =>
        histogram.Record(
            time.GetElapsedTime(key.Since, now).TotalMilliseconds,
            new KeyValuePair<string, object?>("key", key.Key)
        );
}
