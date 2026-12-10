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
/// 子プロセスは標準入力が閉じたら終わり、1 回の問い合わせが長すぎても自分で終わるので、Meltype が強制終了しても残らない。
/// </summary>
internal sealed class PluginHost : IDisposable
{
    /// <summary>
    /// 変換を始めたときに答えを待つ長さ。プラグインは手元の計算だけなので、普段は 1ms もかからない。
    /// 遅い・止まったプラグインがあっても、Space から候補が出るまでの遅れをこれまでにする (変換エンジンの答えを待つ時間とは別)。
    /// 間に合わなかった答えは覚えておき、同じ入力をもう一度変換したときに出す。
    /// </summary>
    internal const int WaitMs = 50;

    // 子プロセスの起動と 1 回の問い合わせを待つ長さ。子プロセスは 1 回の問い合わせが 1 秒を超えたら自分で終わる (src/Meltype.Plugins/Program.cs) ので、
    // これを超えても答えなければ、子プロセスが動いていない (起動できない・止まった) として終わらせる
    private const int AnswerMs = 3000;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _directory;
    private readonly string _hostPath;
    private readonly Func<bool> _logTypedText;
    private readonly LatestRequestWorker<Query> _worker;
    // 子プロセスと、そのときのプラグインのファイル。ワーカー (問い合わせ) とタイマー (Refresh) が _gate の中で使う
    private readonly object _gate = new();
    private Process? _process;
    private string _files = "";
    // 入力スレッドは lock の外で読む
    private volatile bool _enabled;
    private volatile Answer? _last;

    /// <param name="directory">プラグインのフォルダー (データフォルダーの plugins)。</param>
    /// <param name="hostPath">子プロセスの実行ファイル (<see cref="HostPath"/>)。</param>
    /// <param name="logTypedText">設定「ログに入力した文字を残す」。プラグインが投げた例外の文をログに書くか。</param>
    public PluginHost(string directory, string hostPath, Func<bool> logTypedText)
    {
        _directory = directory;
        _hostPath = hostPath;
        _logTypedText = logTypedText;
        _worker = new(Ask);
    }

    /// <summary>同梱の子プロセスの実行ファイル。各 OS の build スクリプトが、同梱の Mozc と同じフォルダー (appDirectory) に置く。</summary>
    internal static string HostPath(string appDirectory) =>
        Path.Combine(appDirectory, OperatingSystem.IsWindows() ? "MeltypePlugins.exe" : "meltype-plugins");

    /// <summary>
    /// 読みへのプラグインの候補。入力スレッドから呼び、答えを <see cref="WaitMs"/> と deadline (Environment.TickCount64) の早いほうまで待つ。
    /// プラグインが無い・間に合わない・失敗したら空。
    /// </summary>
    public IReadOnlyList<string> Candidates(string reading, long deadline)
    {
        if (!_enabled) return [];
        var query = new Query(reading);
        if (_last?.Query != query)
        {
            _worker.Submit(query);
            _worker.Wait(query, Math.Min(WaitMs, ConversionRequest.RemainingMs(deadline)));
        }
        return _last is { } answer && answer.Query == query ? answer.Candidates : [];
    }

    /// <summary>
    /// プラグインのファイルが変わっていたら、子プロセスを起動し直す (ファイルが無くなったら終わらせる)。
    /// フォルダーを読み、子プロセスの起動を待つので、入力スレッドからは呼ばない (Core の起動時と、設定を読み直すタイマー)。
    /// </summary>
    public void Refresh()
    {
        var files = Files(_directory);
        lock (_gate)
        {
            if (files == _files) return;
            _files = files;
            Stop();
            _last = null;
            _enabled = files.Length > 0 && File.Exists(_hostPath);
            // 子プロセスを同梱しないのは Android と、手元で組み立てたもの
            if (files.Length > 0 && !_enabled) Diagnostics.Log.Warn($"プラグインを動かす {Path.GetFileName(_hostPath)} が無いので、プラグインを使えません");
            // 最初の変換で起動を待たないよう、先に起動しておく
            if (_enabled) _process = Start();
        }
    }

    public void Dispose()
    {
        _worker.Dispose();
        lock (_gate)
        {
            _enabled = false;
            Stop();
        }
    }

    /// <summary>ワーカーのスレッドで、子プロセスに 1 つ問い合わせる。</summary>
    private void Ask(Query query)
    {
        lock (_gate)
        {
            if (!_enabled) return;
            _process ??= Start();
            if (_process is not { } process) return;
            try
            {
                process.StandardInput.WriteLine(JsonSerializer.Serialize(new PluginRequest(query.Reading), PluginJsonContext.Default.PluginRequest));
                process.StandardInput.Flush();
            }
            catch (IOException)
            {
                // 子プロセスが落ちていた (書けなくても、終わったことは次の Read で分かる)
            }
            if (Read(process) is { } response) _last = new Answer(query, response.Candidates);
            else Stop();
        }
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

    /// <summary>子プロセスの 1 行の答え。子プロセスが終わった・答えなかったら null。失敗したプラグインはログに書く。</summary>
    private PluginResponse? Read(Process process)
    {
        var line = process.StandardOutput.ReadLineAsync();
        if (!line.Wait(AnswerMs) || line.Result is not { } text)
        {
            Diagnostics.Log.Warn(process.HasExited
                ? $"プラグインを動かすプロセスが終了しました (終了コード {process.ExitCode})。次の変換で起動し直します"
                : $"プラグインを動かすプロセスが {AnswerMs}ms 答えないので終了します");
            return null;
        }
        var response = JsonSerializer.Deserialize(text, PluginJsonContext.Default.PluginResponse)
            ?? throw new InvalidDataException("プラグインを動かすプロセスの答えが null です");
        foreach (var error in response.Errors)
            Diagnostics.Log.Warn($"プラグイン {error.Plugin}: {error.Reason}{(error.Message is { } message ? $" {Diagnostics.Log.Text(message, _logTypedText())}" : "")}");
        return response;
    }

    private void Stop()
    {
        if (_process is { } process) End(process);
        _process = null;
    }

    private static void End(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Kill の前に終わった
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

    private readonly record struct Query(string Reading);

    private sealed record Answer(Query Query, IReadOnlyList<string> Candidates);
}
