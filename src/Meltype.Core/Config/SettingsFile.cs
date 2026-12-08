// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Config;

/// <summary>
/// config.json の設定。<see cref="Current"/> を読んだとき、前に確かめてから <see cref="CheckInterval"/> 経っていれば
/// 更新時刻を見て、変わっていれば読み直す (設定アプリ・エディターは、入力とは別のプロセスで config.json を書く)。
/// 変えるときは、どのプロセスも <see cref="Edit"/> で読み直してから変える。どのスレッドから読んでもよい。
/// </summary>
/// <param name="loaded">読んだ・読み直した・変えたときに、lock の中で呼ぶ (待つ処理をしない)。</param>
public sealed class SettingsFile(string path, Action<Settings>? loaded = null, TimeProvider? time = null)
{
    private readonly object _gate = new();

    /// <summary>1 打鍵で何度も読むので、更新時刻を見るのはこの間隔に 1 回まで。保存してから効くまで、この分だけ遅れる。</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private Settings? _settings;
    private DateTime _writeTime;
    // 前に更新時刻を確かめた時刻 (_time.GetTimestamp)
    private long _checkedAt;
    private bool _failed;

    public Settings Current
    {
        get
        {
            lock (_gate) return Read();
        }
    }

    /// <summary>
    /// config.json を読み直してから change で変えて保存する (ほかのプロセスが直前に書いた値を、間隔の間の古い設定で戻さない)。
    /// change が null を返したら保存せずに null を返す。
    /// 保存できなければ、useUnsaved なら (入力する Meltype の一時停止など) ログに書いてこのプロセスでは変えた設定を使い、そうでなければ例外にする (設定アプリが利用者に知らせる)。
    /// </summary>
    public Settings? Edit(Func<Settings, Settings?> change, bool useUnsaved = false)
    {
        lock (_gate)
        {
            if (change(Read(force: true)) is not { } edited) return null;
            var next = edited.Clone().Normalize();
            try
            {
                next.Save(path);
                _writeTime = File.GetLastWriteTimeUtc(path);
            }
            catch (Exception ex) when (useUnsaved && DataFile.IsFileError(ex))
            {
                Diagnostics.Log.Warn($"config.json を保存できませんでした: {ex.Message}");
            }
            _settings = next;
            _checkedAt = _time.GetTimestamp();
            _failed = false;
            // 受け手が前の設定と比べるので、読み直しと同じく lock の中で知らせる
            loaded?.Invoke(next);
            return next;
        }
    }

    private Settings Read(bool force = false)
    {
        if (_settings is not null && !force && _time.GetElapsedTime(_checkedAt) < CheckInterval) return _settings;
        _checkedAt = _time.GetTimestamp();
        // 読む前の時刻を覚える。読んでいる間に書かれても、次に読み直す (Load の移行で保存したときも 1 回読み直す)
        DateTime writeTime;
        try
        {
            writeTime = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (_settings is not null && ex is IOException or UnauthorizedAccessException)
        {
            // 更新時刻を読めなければ、前の設定を使い続けて次の間隔でまた確かめる
            return _settings;
        }
        var changed = writeTime != _writeTime;
        // 読み直せなかったときは、更新時刻が変わらなくても (権限を直したなど) 次の間隔でまた読む
        if (_settings is not null && !changed && !_failed) return _settings;
        _writeTime = writeTime;
        if (_settings is null) _settings = Settings.Load(path);
        else
        {
            // 読み直しで無い・読めないのは、エディターが書いている途中のことがある (元のファイルを別名に移してから書くエディターもある)。
            // 既定値に戻さず (.broken も作らず)、前の設定を使い続ける
            if (!File.Exists(path)) return _settings;
            try
            {
                _settings = Settings.LoadOrThrow(path);
                _failed = false;
            }
            catch (Exception ex)
            {
                // 利用者が書いた中身から出る例外は型で分けられない (DataFile)。読み直すたびにログを書かないように、書くのは更新時刻が変わったときだけ
                if (changed) DataFile.ReportUnreadable("config.json (前の設定を使い続けます) ", ex);
                _failed = true;
                return _settings;
            }
        }
        loaded?.Invoke(_settings);
        return _settings;
    }
}
