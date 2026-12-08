// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Config;

/// <summary>
/// 学習データの保存を、変わってから <see cref="Delay"/> 後にまとめて行う (確定のたびにファイルを丸ごと書き直さない)。
/// 学習データに渡さなければ、変わるたびにすぐ保存する。
/// </summary>
/// <param name="delay">変わってから保存するまでの最長の時間。</param>
/// <param name="time">保存を待つタイマーの時計 (テストでは進め方を決められる偽物)。</param>
public sealed class LearningSaves(TimeSpan delay, TimeProvider? time = null)
{
    private readonly List<WeakReference<DeferredSaver>> _savers = [];

    internal TimeSpan Delay => delay;

    internal TimeProvider Time { get; } = time ?? TimeProvider.System;

    /// <summary>まだ保存していない学習データを、すぐに保存する (終了・ログオフ・強制終了の合図のときに呼ぶ)。</summary>
    public void FlushAll()
    {
        List<DeferredSaver> savers;
        lock (_savers) savers = _savers.Select(saver => saver.TryGetTarget(out var target) ? target : null).OfType<DeferredSaver>().ToList();
        foreach (var saver in savers) saver.Flush();
    }

    internal void Add(DeferredSaver saver)
    {
        lock (_savers)
        {
            _savers.RemoveAll(s => !s.TryGetTarget(out _));
            _savers.Add(new WeakReference<DeferredSaver>(saver));
        }
    }
}

/// <param name="saves">まとめて保存する時間と時計。null なら変わるたびにすぐ保存する。</param>
internal sealed class DeferredSaver
{
    private readonly Func<bool> _write;
    private readonly LearningSaves? _saves;
    private readonly object _gate = new();
    private readonly object _writing = new();
    private ITimer? _timer;
    private bool _pending;

    public DeferredSaver(Func<bool> write, LearningSaves? saves)
    {
        _write = write;
        _saves = saves;
        saves?.Add(this);
    }

    public void Request()
    {
        if (_saves is null)
        {
            _write();
            return;
        }
        lock (_gate)
        {
            _pending = true;
            _timer ??= _saves.Time.CreateTimer(_ => Flush(), null, _saves.Delay, Timeout.InfiniteTimeSpan);
        }
    }

    public void Flush() => Write(onlyPending: true);

    /// <summary>すぐに書く (リセット・削除)。</summary>
    public void WriteNow() => Write(onlyPending: false);

    private void Write(bool onlyPending)
    {
        // タイマーが書いている途中なら、書き終わるまで待つ (終了の前に呼ぶので)
        lock (_writing)
        {
            lock (_gate)
            {
                if (onlyPending && !_pending) return;
                _pending = false;
                _timer?.Dispose();
                _timer = null;
            }
            // 書けなかったら、次に変わったとき・終了のときにもう一度書く
            if (!_write()) lock (_gate) _pending = true;
        }
    }
}
