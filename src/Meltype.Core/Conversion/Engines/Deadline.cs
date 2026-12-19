// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Conversion.Engines;

/// <summary>
/// 変換エンジンの答えを待ってよい時刻。作った時計 (<see cref="TimeProvider"/>) で残りを測るので、待つ側に時計を別に渡さない (テストは偽の時計で時間切れにする)。
/// <see cref="Unbounded"/> は答えるまで待つ (結果を後から受け取れないフロント: --repro・--self-test)。<see cref="Expired"/> は待たない。
/// </summary>
internal readonly record struct Deadline
{
    private readonly TimeProvider? _time;
    private readonly long _timestamp;
    private readonly bool _unbounded;

    private Deadline(TimeProvider? time, long timestamp, bool unbounded)
    {
        _time = time;
        _timestamp = timestamp;
        _unbounded = unbounded;
    }

    public static Deadline Unbounded { get; } = new(null, 0, unbounded: true);

    public static Deadline Expired { get; } = new(null, 0, unbounded: false);

    /// <summary>time の今から wait だけ後。</summary>
    public static Deadline After(TimeProvider time, TimeSpan wait) => new(time, time.GetTimestamp() + (long)(wait.TotalSeconds * time.TimestampFrequency), unbounded: false);

    public bool IsUnbounded => _unbounded;

    /// <summary>残りの時間。過ぎていれば 0、<see cref="Unbounded"/> なら <see cref="Timeout.InfiniteTimeSpan"/>。</summary>
    public TimeSpan Remaining =>
        _unbounded ? Timeout.InfiniteTimeSpan
        : _time is null ? TimeSpan.Zero
        : TimeSpan.FromSeconds(Math.Max(0, _timestamp - _time.GetTimestamp()) / (double)_time.TimestampFrequency);

    public bool Passed => !_unbounded && Remaining <= TimeSpan.Zero;

    /// <summary>task が終わるまで、この時刻まで待つ。終わったら true。</summary>
    public bool Wait(Task task)
    {
        if (_unbounded)
        {
            task.Wait();
            return true;
        }
        if (Passed) return task.IsCompleted;
        try
        {
            task.WaitAsync(Remaining, _time!).Wait();
            return true;
        }
        catch (AggregateException ex) when (ex.InnerException is TimeoutException)
        {
            return false;
        }
    }
}
