// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Conversion.Engines;

/// <summary>
/// 1 つのスレッドで、処理中の 1 件と最後に頼まれた 1 件だけを処理する。古い予約は処理せずに捨てる。
/// 結果は process が変換エンジンのキャッシュに入れる (入力スレッドは次の問い合わせでキャッシュから読む)。
/// </summary>
/// <param name="process">1 件を処理する。ワーカーのスレッドで呼ぶ。</param>
/// <param name="settle">打鍵が続く間の要求をまとめるために、処理を始める前に待つ時間。Wait で待たれている要求は待たない。</param>
/// <param name="time">settle を測る時計。</param>
/// <param name="start">ワーカーの処理を動かす先。null なら thread pool。</param>
internal sealed class LatestRequestWorker<TRequest>(Action<TRequest> process, TimeSpan settle, TimeProvider time, Action<Action>? start = null) : IDisposable
    where TRequest : struct, IEquatable<TRequest>
{
    private readonly object _gate = new();
    private TRequest? _pending;
    private long _pendingSince;
    private TRequest? _active;
    private bool _running;
    private bool _urgent;
    private bool _disposed;

    /// <summary>request を最後の要求にする。処理中の要求と同じなら、古い予約を捨てるだけ。</summary>
    public void Submit(TRequest request)
    {
        lock (_gate)
        {
            if (_disposed) return;
            // 前の推論中に次の要求が待った時間も数える。予約を上書きするたびに計り直すと、連打中に変換が始まらない。
            if (settle > TimeSpan.Zero && _pending is null) _pendingSince = time.GetTimestamp();
            _pending = Same(_active, request) ? null : request;
            if (_running || _pending is null) return;
            _running = true;
            if (start is not null) start(Run);
            else _ = Task.Run(Run);
        }
    }

    /// <summary>処理中も予約も無いときだけ、request を頼む。答えを待っている要求の予約を上書きしない。</summary>
    public void SubmitIfIdle(TRequest request)
    {
        lock (_gate)
        {
            if (!_running) Submit(request);
        }
    }

    /// <summary>request の処理が終わるまで deadline まで待つ。終わった (または処理の予定が無い) なら true。</summary>
    public bool Wait(TRequest request, Deadline deadline)
    {
        lock (_gate)
        {
            if (!IsQueued(request)) return true;
            if (deadline.Passed) return false;
            _urgent = true;
            Monitor.PulseAll(_gate);
            var passed = false;
            using var timer = deadline.OnPassed(() => Wake(() => passed = true));
            while (IsQueued(request))
            {
                if (passed || deadline.Passed) return false;
                Monitor.Wait(_gate);
            }
            return true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _pending = null;
            Monitor.PulseAll(_gate);
        }
    }

    private bool IsQueued(TRequest request) => !_disposed && (Same(_active, request) || Same(_pending, request));

    // 時計のタイマーから呼ぶ。_gate の中で印を付けて、待っているスレッドを起こす
    private void Wake(Action mark)
    {
        lock (_gate)
        {
            mark();
            Monitor.PulseAll(_gate);
        }
    }

    // 予約から settle が過ぎるまで待つ (Wait で待たれたら・止めたら待たない)
    private void Settle()
    {
        if (settle <= TimeSpan.Zero || _urgent || _disposed) return;
        // 予約が無いときは、処理の直後から次の打鍵をまとめる。
        var remaining = _pending is null ? settle : settle - time.GetElapsedTime(_pendingSince);
        if (remaining <= TimeSpan.Zero) return;
        var settled = false;
        using var timer = time.CreateTimer(_ => Wake(() => settled = true), null, remaining, Timeout.InfiniteTimeSpan);
        while (!settled && !_urgent && !_disposed) Monitor.Wait(_gate);
    }

    private static bool Same(TRequest? a, TRequest b) => a is { } value && value.Equals(b);

    private void Run()
    {
        while (true)
        {
            TRequest request;
            lock (_gate)
            {
                Settle();
                _urgent = false;
                if (_disposed || _pending is not { } pending)
                {
                    _running = false;
                    return;
                }
                request = pending;
                _pending = null;
                _active = request;
            }
            try
            {
                process(request);
            }
            catch (Exception ex)
            {
                // 背景の処理の一番外。変換エンジンの失敗は中で捕まえるので、ここに来るのはコードの誤り。
                // 投げ直すとアプリごと落ちて入力できなくなるので、中身 (場所) をログに書いて次の要求を続ける
                Diagnostics.Log.Error($"背景の変換に失敗しました: {ex}");
            }
            lock (_gate)
            {
                _active = null;
                Monitor.PulseAll(_gate);
            }
        }
    }
}
