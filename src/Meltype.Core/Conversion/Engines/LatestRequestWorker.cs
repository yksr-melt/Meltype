// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Threading.Channels;

namespace Meltype.Conversion.Engines;

/// <summary>
/// 1 つのループで、処理中の 1 件と最後に頼まれた 1 件だけを処理する。古い予約は処理せずに捨てる。
/// 結果は process が変換エンジンのキャッシュに入れる (入力スレッドは次の問い合わせでキャッシュから読む)。
/// </summary>
/// <param name="process">1 件を処理する。ワーカーのスレッドで呼ぶ。</param>
/// <param name="settle">打鍵が続く間の要求をまとめるために、予約してから処理を始めるまで待つ時間。予約を上書きしても延ばさない。答えを待たれている要求は待たない。</param>
/// <param name="time">settle を測る時計。</param>
internal sealed class LatestRequestWorker<TRequest> : IDisposable
    where TRequest : struct, IEquatable<TRequest>
{
    private readonly object _gate = new();
    private readonly Action<TRequest> _process;
    private readonly TimeSpan _settle;
    private readonly TimeProvider _time;
    // 予約は 1 件だけ。上書きされた予約は処理せずに完了にする (待っている側は控えを読み、無ければ答えなし)
    private readonly Channel<Entry> _pending;
    // 答えを待たれている要求が来たら Cancel して、settle の待ちを止める。処理を始めるときに作り直す
    private CancellationTokenSource _flush = new();
    private Entry? _active;

    // Since: 最初の予約の時刻 (予約を上書きしても引き継ぐ)。Done: 処理が終わった・捨てた
    private sealed record Entry(TRequest Request, long Since, TaskCompletionSource Done);

    public LatestRequestWorker(Action<TRequest> process, TimeSpan settle, TimeProvider time)
    {
        _process = process;
        _settle = settle;
        _time = time;
        _pending = Channel.CreateBounded<Entry>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest },
            dropped => dropped.Done.TrySetResult());
        _ = Task.Run(RunAsync);
    }

    /// <summary>request を最後の要求にする。処理中の要求と同じなら、古い予約を捨てるだけ。</summary>
    public void Submit(TRequest request) => Enqueue(request, urgent: false);

    /// <summary>処理中も予約も無いときだけ、request を頼む。答えを待っている要求の予約を上書きしない。</summary>
    public void SubmitIfIdle(TRequest request)
    {
        lock (_gate)
        {
            if (_active is null && !_pending.Reader.TryPeek(out _)) Enqueue(request, urgent: false);
        }
    }

    /// <summary>request を最後の要求にして、処理が終わるまで deadline まで待つ。終わった (または処理の予定が無い) なら true。</summary>
    public bool SubmitAndWait(TRequest request, Deadline deadline) => deadline.Wait(Enqueue(request, urgent: !deadline.Passed));

    public void Dispose()
    {
        lock (_gate)
        {
            _pending.Writer.TryComplete();
            while (_pending.Reader.TryRead(out var pending)) pending.Done.TrySetResult();
            _active?.Done.TrySetResult();
            _flush.Cancel();
        }
    }

    private Task Enqueue(TRequest request, bool urgent)
    {
        lock (_gate)
        {
            if (urgent) _flush.Cancel();
            if (_active is { } active && active.Request.Equals(request))
            {
                if (_pending.Reader.TryRead(out var stale)) stale.Done.TrySetResult();
                return active.Done.Task;
            }
            var queued = _pending.Reader.TryPeek(out var pending);
            if (queued && pending!.Request.Equals(request)) return pending.Done.Task;
            var entry = new Entry(request, queued ? pending!.Since : _time.GetTimestamp(), new(TaskCreationOptions.RunContinuationsAsynchronously));
            // 止めたあと (書き込みを閉じたあと) の要求は処理しない
            if (!_pending.Writer.TryWrite(entry)) entry.Done.TrySetResult();
            return entry.Done.Task;
        }
    }

    private async Task RunAsync()
    {
        while (await _pending.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            await SettleAsync().ConfigureAwait(false);
            Entry entry;
            lock (_gate)
            {
                if (!_pending.Reader.TryRead(out var next)) continue;
                entry = next;
                _active = entry;
                if (_flush.IsCancellationRequested) _flush = new();
            }
            try
            {
                _process(entry.Request);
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
                entry.Done.TrySetResult();
            }
        }
    }

    // 予約から settle が過ぎるまで待つ (答えを待たれたら・止めたら待たない)
    private async Task SettleAsync()
    {
        CancellationToken flush;
        TimeSpan remaining;
        lock (_gate)
        {
            if (!_pending.Reader.TryPeek(out var pending)) return;
            flush = _flush.Token;
            remaining = _settle - _time.GetElapsedTime(pending.Since);
        }
        if (remaining <= TimeSpan.Zero) return;
        try
        {
            await Task.Delay(remaining, _time, flush).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
