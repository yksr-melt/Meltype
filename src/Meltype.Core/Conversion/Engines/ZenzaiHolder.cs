// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Conversion.Engines;

/// <summary>
/// Zenzai (llama-server + zenz の GGUF) の持ち主。設定で ON のときだけ作り、指定の場所・GPU の設定が変わるたびに作り直す。
/// 使えなくなった (作れない・何度も失敗して ZenzaiConverter が諦めた) ときは止めて、
/// しばらくたってから作り直す (打つたびに例外にしない。一時的な失敗で、ずっと止めたままにもしない。#973)。
/// 続けて使えないときは、待つ時間を <see cref="RetryAfter"/> から倍にしていく (<see cref="MaxRetryAfter"/> まで)。
/// 止める (Dispose) のはここだけで、使う側 (HybridConverter) は止めない。
/// </summary>
/// <param name="create">llama-server と GGUF の場所と使う GPU から作る (Meltype では <see cref="CreateAndWarmUp"/>)。</param>
internal sealed class ZenzaiHolder(Func<string, string, string, ZenzaiConverter> create, TimeProvider? time = null)
    : IDisposable
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Func<string, string, string, ZenzaiConverter> _create = create;
    private ZenzaiConverter? _zenzai;
    private string _key = "";
    // 止めた時刻 (_time.GetTimestamp) と、作り直すまで待つ時間 (待たないなら 0)
    private long _stoppedAt;
    private TimeSpan _wait;
    // 続けて使えなかった回数 (待つ時間を延ばす)。場所が変わったとき、一度でも答えたものが失敗したときは 0 から
    private int _failures;
    // 作れなかったときの例外の中身を、この場所でもう書いたか (2 回目からは要点だけ書く)
    private bool _loggedCreateError;
    // 止めた (Meltype の終了)。止めた後に変換が来ても、llama-server を作り直さない (作ると止める人がいない)
    private volatile bool _disposed;

    /// <summary>使えなくなってから、もう一度作るまでの最初の時間。</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    /// <summary>続けて使えないときに、待つ時間の上限。</summary>
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromHours(1);

    /// <summary>今の Zenzai。場所が空 (OFF) なら止めて null。作れない・止めて待っている間・止めた後も null (変換は Mozc で続ける)。</summary>
    public ZenzaiConverter? Get(string serverPath, string modelPath, string device = "")
    {
        if (_disposed) return null;
        var server = serverPath.Trim();
        var model = modelPath.Trim();
        if (server.Length == 0 || model.Length == 0)
        {
            // OFF にした・場所を空にしたら、llama-server を止める (メモリと CPU を使い続けないように)
            Stop();
            _key = "";
            return null;
        }
        device = device.Trim();
        var key = server + "|" + model + "|" + device;
        if (key != _key)
        {
            Stop();
            _key = key;
            _wait = TimeSpan.Zero;
            _failures = 0;
            _loggedCreateError = false;
        }
        // 何度も失敗して諦めた (llama-server が起動しない・答えない・空の答えが続く。例外にはならない) ときも、止めて待ってから作り直す。
        // 場所にファイルが無いときは諦めない (ZenzaiConverter が使えないと答えるだけ) ので、場所を直すまでそのまま
        if (_zenzai is { GaveUp: true }) StopAndWait("Zenzai が何度も変換できなかったので止めました");
        if (_zenzai is null && _time.GetElapsedTime(_stoppedAt) >= _wait)
        {
            try
            {
                _zenzai = _create(server, model, device);
            }
            catch (Exception ex)
            {
                // 作れないとき (#973: 同梱の .NET に System.Net.Http が無い) は、変換は Mozc で続ける。
                // アセンブリが欠けている・合わないときの例外は、FileNotFoundException・TypeLoadException・MissingMethodException・BadImageFormatException など
                // 型で列挙しきれないので、作る所は型で絞らない (絞ると入力のスレッドまで届き、打つたびに作り直して同じ例外になる)
                // (HybridConverter は Zenzai が無ければ今までどおり変換する)。例外の中身を書くのは、この場所で 1 回目だけ
                var wait = WaitBeforeRetry();
                var detail = _loggedCreateError ? ex.Message : ex.ToString();
                _loggedCreateError = true;
                Diagnostics.Log.Error($"Zenzai を使えないので、Mozc で変換します ({wait.TotalMinutes} 分後にもう一度試します): {detail}");
            }
        }
        return _zenzai;
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }

    /// <summary>Zenzai の今の状態 (トレイのアイコンのツールチップに出す。issue #1152)。OFF・まだ一度も変換していなければ null。</summary>
    public string? Status => _key.Length == 0 ? null : _zenzai switch
    {
        null => "使えません (しばらくしてもう一度試します。ログに理由があります)",
        { IsInstalled: false } => "llama-server かモデルが見つかりません",
        { IsAvailable: false } => "使えません (llama-server が答えません。しばらくしてもう一度試します)",
        { IsReady: false } => "起動中",
        { IsResting: true } => "応答が遅いので、少し休んでいます",
        _ => "使えます",
    };

    private void StopAndWait(string reason)
    {
        // 一度でも答えたものの失敗は、一時的なものとして最初の待ち時間から
        if (_zenzai is { HasAnswered: true }) _failures = 0;
        Stop();
        var wait = WaitBeforeRetry();
        Diagnostics.Log.Info($"{reason}。{wait.TotalMinutes} 分後にもう一度使います");
    }

    private void Stop()
    {
        _zenzai?.Dispose();
        _zenzai = null;
    }

    private TimeSpan WaitBeforeRetry()
    {
        _failures++;
        _wait = TimeSpan.FromTicks(Math.Min(MaxRetryAfter.Ticks, RetryAfter.Ticks << Math.Min(_failures - 1, 20)));
        _stoppedAt = _time.GetTimestamp();
        return _wait;
    }

    /// <summary>llama-server を起動して、最初の変換を待たずにモデルを読ませておく。</summary>
    /// <param name="serverRecords">起動した llama-server を記録するフォルダー (<see cref="ZenzaiConverter.ServerRecords"/>)。</param>
    /// <param name="mozc">作る ZenzaiConverter に渡す、答えを確かめる Mozc。</param>
    internal static ZenzaiConverter CreateAndWarmUp(string server, string model, string device, string serverRecords, MozcConverter? mozc, TimeProvider? time)
    {
        var zenzai = new ZenzaiConverter(server, model, serverRecords, device: device, mozc: mozc, time: time);
        try
        {
            if (zenzai.IsInstalled) zenzai.WarmUp();
            return zenzai;
        }
        catch
        {
            zenzai.Dispose();
            throw;
        }
    }
}
