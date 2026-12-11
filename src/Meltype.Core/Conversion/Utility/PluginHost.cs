// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Meltype.Config;
using Meltype.Conversion.Engines;

namespace Meltype.Conversion.Utility;

/// <summary>
/// プラグイン (データフォルダーの plugins/*.js) を動かす子プロセス (src/Meltype.Plugins) を起動し、変換を始めたときの候補を問い合わせる。
/// プラグインは Meltype の外の人が書いたコードなので、入力する Meltype のプロセスでは動かさない (子プロセスが落ちても止まっても、入力は止まらない)。
/// 子プロセスは、プラグインのファイルがあるときだけ起動し、ファイルが変わったら起動し直す (<see cref="Refresh"/>)。
/// 落ちた・答えなかった子プロセスは終わらせ、次の問い合わせで起動し直す。
/// 子プロセスは標準入力が閉じたら終わり、1 つのプラグインが長すぎても自分で終わるので、Meltype が強制終了しても残らない。
/// </summary>
internal sealed class PluginHost : IDisposable
{
    /// <summary>
    /// 変換を始めたときに答えを待つ長さ。手元の計算だけのプラグインは、普段は 1ms もかからない。
    /// 遅い・止まったプラグインがあっても、Space から候補が出るまでの遅れをこれまでにする (変換エンジンの答えを待つ時間とは別)。
    /// 間に合わなかった答え (ネットに問い合わせるプラグインなど) は、届いたときに <see cref="Answered"/> で知らせて候補に足す。
    /// </summary>
    internal const int WaitMs = 50;

    // 子プロセスが動いていない (止まった) とみなす長さ。子プロセスは、1 つのプラグインが制限 (5 秒) を超えても終わらなければ自分で終わる
    // (src/Meltype.Plugins/Program.cs) ので、プラグインが多くて遅いだけなら、これより先に答える
    private const int AnswerMs = 60_000;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _directory;
    private readonly string _hostPath;
    private readonly Func<bool> _logTypedText;
    private readonly LatestRequestWorker<Query> _worker;
    // 子プロセスと、そのときのプラグインのファイル。ワーカー (問い合わせ)・タイマー (Refresh)・Dispose が _gate の中で読み書きする。
    // 子プロセスとのやり取り (プラグインを動かす数秒) は lock の外で行い、Refresh と Dispose を待たせない。
    // _generation は、ワーカーが lock の外で起動した子プロセスが、その間にファイルが変わって古くなっていないかを見るため
    private readonly object _gate = new();
    private Process? _process;
    private string _files = "";
    private long _generation;
    // 最後の答えと、入力スレッドが待ちきれなかった問い合わせ。入力スレッドとワーカーが _answerGate の中で読み書きする
    private readonly object _answerGate = new();
    private Answer? _last;
    private long _missed;
    private long _sequence;
    // 入力スレッドは lock の外で読む
    private volatile bool _enabled;

    /// <param name="directory">プラグインのフォルダー (データフォルダーの plugins)。</param>
    /// <param name="hostPath">子プロセスの実行ファイル (<see cref="HostPath"/>)。</param>
    /// <param name="logTypedText">設定「ログに入力した文字を残す」。プラグインが投げた例外の文と console に書いた文を、そのままログに書くか。</param>
    public PluginHost(string directory, string hostPath, Func<bool> logTypedText)
    {
        _directory = directory;
        _hostPath = hostPath;
        _logTypedText = logTypedText;
        _worker = new(Ask);
    }

    /// <summary>入力スレッドが待ちきれなかった答えが届いた (入力欄に refresh を送る)。ワーカーのスレッドで呼ぶ。</summary>
    public event Action? Answered;

    /// <summary>同梱の子プロセスの実行ファイル。各 OS の build スクリプトが、同梱の Mozc と同じフォルダー (appDirectory) に置く。</summary>
    internal static string HostPath(string appDirectory) =>
        Path.Combine(appDirectory, OperatingSystem.IsWindows() ? "MeltypePlugins.exe" : "meltype-plugins");

    /// <summary>
    /// 読みへのプラグインの候補。入力スレッドから呼ぶ。プラグインは前の呼び出しを覚えていることがある (おみくじ・回数など) ので、変換するたびに動かし、
    /// 答えを <see cref="WaitMs"/> と deadline (Environment.TickCount64) の早いほうまで待つ。間に合わなければ同じ読みの前の答えを返し、
    /// 届いたら <see cref="Answered"/> で知らせる。deadline を過ぎていれば (届いた答えで変換し直すとき) 動かさずに、最後の答えを返す。
    /// プラグインが無い・答えが無いなら空。
    /// </summary>
    public IReadOnlyList<string> Candidates(string reading, long deadline)
    {
        if (!_enabled) return [];
        var wait = Math.Min(WaitMs, ConversionRequest.RemainingMs(deadline));
        if (wait > 0)
        {
            var query = new Query(reading, Interlocked.Increment(ref _sequence));
            _worker.Submit(query);
            var done = _worker.Wait(query, wait);
            lock (_answerGate)
            {
                if (!done && _last?.Id != query.Id) _missed = query.Id;
            }
        }
        lock (_answerGate) return _last is { } answer && answer.Reading == reading ? answer.Candidates : [];
    }

    /// <summary>
    /// プラグインのファイルが変わっていたら、子プロセスを起動し直す (ファイルが無くなったら終わらせる)。
    /// フォルダーを読むので、入力スレッドからは呼ばない (Core の起動時と、設定を読み直すタイマー)。
    /// </summary>
    public void Refresh()
    {
        var files = Files(_directory);
        Process? old;
        lock (_gate)
        {
            if (files == _files) return;
            _files = files;
            _generation++;
            old = _process;
            _process = null;
            _enabled = files.Length > 0 && File.Exists(_hostPath);
            lock (_answerGate) _last = null;
        }
        if (old is not null) End(old);
        // 子プロセスを同梱しないのは Android と、手元で組み立てたもの
        if (files.Length > 0 && !_enabled) Diagnostics.Log.Warn($"プラグインを動かす {Path.GetFileName(_hostPath)} が無いので、プラグインを使えません");
        // 最初の変換で起動を待たないよう、先にワーカーで起動しておく (読みの無い問い合わせ)
        if (_enabled) _worker.Submit(new Query(null, Interlocked.Increment(ref _sequence)));
    }

    public void Dispose()
    {
        _worker.Dispose();
        Process? process;
        lock (_gate)
        {
            _enabled = false;
            _generation++;
            process = _process;
            _process = null;
        }
        if (process is not null) End(process);
    }

    /// <summary>ワーカーのスレッドで、子プロセスに 1 つ問い合わせる。読みが無ければ、子プロセスを起動するだけ。</summary>
    private void Ask(Query query)
    {
        Process? process;
        long generation;
        lock (_gate)
        {
            if (!_enabled) return;
            process = _process;
            generation = _generation;
        }
        if (process is null)
        {
            if (Start() is not { } started) return;
            bool current;
            lock (_gate)
            {
                // 起動している間に、ファイルが変わった・Meltype が終わったなら捨てる
                current = _generation == generation;
                if (current) _process = started;
            }
            if (!current)
            {
                End(started);
                return;
            }
            process = started;
        }
        if (query.Reading is not { } reading) return;
        PluginResponse? response;
        try
        {
            process.StandardInput.WriteLine(JsonSerializer.Serialize(new PluginRequest(reading), PluginJsonContext.Default.PluginRequest));
            process.StandardInput.Flush();
            response = Read(process);
        }
        // 子プロセスが落ちていた、または Refresh・Dispose が終わらせた (読んでいる途中に閉じた出力は、Task の AggregateException で来る)
        catch (Exception ex) when (ex is IOException or InvalidOperationException or AggregateException)
        {
            response = null;
        }
        if (response is null)
        {
            lock (_gate)
            {
                if (_process == process) _process = null;
            }
            End(process);
            return;
        }
        bool missed;
        lock (_gate)
        {
            if (_generation != generation) return;
            lock (_answerGate)
            {
                _last = new Answer(reading, query.Id, response.Candidates);
                missed = _missed == query.Id;
            }
        }
        if (missed) Answered?.Invoke();
    }

    /// <summary>子プロセスを起動し、プラグインを読み終えるまで待つ。起動できなければ null。</summary>
    private Process? Start()
    {
        var info = new ProcessStartInfo(_hostPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
        };
        info.ArgumentList.Add(_directory);
        try
        {
            var process = Process.Start(info) ?? throw new Win32Exception("プラグインを動かすプロセスを起動できませんでした");
            // 子プロセスのエラー出力 (落ちたときの .NET のスタックトレース) は、入力するプロセスのエラー出力 (IBus・fcitx5 のログ) に混ぜずに読み捨てる。
            // 落ちたことは終了コードでログに書く (Read)
            process.ErrorDataReceived += static (_, _) => { };
            process.BeginErrorReadLine();
            if (Read(process) is not null) return process;
            End(process);
            return null;
        }
        catch (Win32Exception ex)
        {
            Diagnostics.Log.Warn($"プラグインを動かす {Path.GetFileName(_hostPath)} を起動できませんでした: {ex.Message}");
            return null;
        }
    }

    /// <summary>子プロセスの 1 行の答え。子プロセスが終わった・答えなかったら null。失敗したプラグインと、プラグインが console に書いた文をログに書く。</summary>
    private PluginResponse? Read(Process process)
    {
        var line = process.StandardOutput.ReadLineAsync();
        if (!line.Wait(AnswerMs) || line.Result is not { } text)
        {
            Diagnostics.Log.Warn(process.HasExited
                ? $"プラグインを動かすプロセスが終了しました (終了コード {process.ExitCode})。次の変換で起動し直します"
                : $"プラグインを動かすプロセスが {AnswerMs / 1000} 秒答えないので終了します");
            return null;
        }
        PluginResponse? response;
        try
        {
            response = JsonSerializer.Deserialize(text, PluginJsonContext.Default.PluginResponse);
        }
        catch (JsonException)
        {
            response = null;
        }
        if (response is null || response.Candidates is null || response.Errors is null || response.Logs is null)
        {
            Diagnostics.Log.Warn("プラグインを動かすプロセスから正しくない答えが届いたので終了します");
            return null;
        }
        foreach (var error in response.Errors)
            Diagnostics.Log.Warn($"プラグイン {error.Plugin}: {error.Reason}{(error.Message is { } message ? $" {Diagnostics.Log.Text(message, _logTypedText())}" : "")}");
        foreach (var log in response.Logs)
            Diagnostics.Log.Info($"プラグイン {log.Plugin}: {Diagnostics.Log.Text(log.Message, _logTypedText())}");
        return response;
    }

    private static void End(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Kill の前に終わった、またはほかのスレッドが終わらせた
        }
        process.Dispose();
    }

    /// <summary>プラグインのファイル (名前・大きさ・更新日時) を 1 つの文字列にしたもの。無ければ空。</summary>
    private static string Files(string directory)
    {
        try
        {
            if (!Directory.Exists(directory)) return "";
            return string.Join('\n', new DirectoryInfo(directory).EnumerateFiles("*.js").OrderBy(f => f.Name, StringComparer.Ordinal)
                .Select(f => $"{f.Name}\t{f.Length}\t{f.LastWriteTimeUtc.Ticks}"));
        }
        catch (Exception ex) when (DataFile.IsFileError(ex))
        {
            Diagnostics.Log.Warn($"プラグインのフォルダーを読めませんでした: {ex.Message}");
            return "";
        }
    }

    /// <summary>1 回の問い合わせ。Id は問い合わせごとに違うので、同じ読みを続けて変換しても、そのたびにプラグインを動かす。</summary>
    private readonly record struct Query(string? Reading, long Id);

    private sealed record Answer(string Reading, long Id, IReadOnlyList<string> Candidates);
}
