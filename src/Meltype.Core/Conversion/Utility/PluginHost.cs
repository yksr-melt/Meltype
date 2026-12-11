// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Meltype.Config;
using Meltype.Conversion.Engines;
using Meltype.Input;

namespace Meltype.Conversion.Utility;

/// <summary>
/// プラグイン (データフォルダーの plugins/*.js) を動かす子プロセス (src/Meltype.Plugins) を起動し、プラグインの関数を呼ぶ。
/// プラグインは Meltype の外の人が書いたコードなので、入力する Meltype のプロセスでは動かさない (子プロセスが落ちても止まっても、入力は止まらない)。
/// 子プロセスは、プラグインのファイルがあるときだけ起動し、ファイルか許可・設定 (settings.json) が変わったら起動し直す (<see cref="Refresh"/>)。
/// 落ちた・答えなかった子プロセスは終わらせ、次の問い合わせで起動し直す。
/// 子プロセスは標準入力が閉じたら終わり、1 つのプラグインが長すぎても自分で終わるので、Meltype が強制終了しても残らない。
/// 入力スレッドは子プロセスとやり取りしない (書くのも読むのも別のスレッド)。答えを <see cref="WaitMs"/> まで待つだけ。
/// </summary>
internal sealed class PluginHost : IDisposable
{
    /// <summary>
    /// 入力スレッドが答えを待つ長さ。手元の計算だけのプラグインは、普段は 1ms もかからない。
    /// 遅い・止まったプラグインがあっても、キー 1 つ・Space から候補が出るまでの遅れをこれまでにする (変換エンジンの答えを待つ時間とは別)。
    /// 間に合わなかった変換の候補 (ネットに問い合わせるプラグインなど) は、届いたときに <see cref="Answered"/> で知らせて候補に足す。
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
    // 子プロセスと、そのときのプラグインのファイル。ワーカー・タイマー (Refresh)・Dispose・子プロセスを読むスレッドが _gate の中で読み書きし、
    // 入力スレッドは lock の外で読む。_generation は、lock の外で起動した子プロセスが、その間にファイルが変わって古くなっていないかを見るため
    private readonly object _gate = new();
    private volatile Channel? _channel;
    private string _files = "";
    private long _generation;
    private volatile bool _enabled;
    // 子プロセスの起動は 1 つずつ行う。入力スレッドは起動を待たない (スレッドプールで起動する)
    private readonly object _startGate = new();
    private int _starting;
    // 最後の変換の答えと、入力スレッドが待ちきれなかった変換。入力スレッドとワーカーが _answerGate の中で読み書きする
    private readonly object _answerGate = new();
    private Answer? _last;
    private long _missed;
    private long _sequence;
    // プラグインごとの最後の meltype.hint (ファイル名の順)。子プロセスを読むスレッドが書き、入力スレッドが読む
    private volatile IReadOnlyList<PluginHint> _hints = [];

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

    /// <summary>入力スレッドが待ちきれなかった変換の候補か、プラグインの案内 (meltype.hint) が届いた (入力欄に refresh を送る)。入力スレッドでないスレッドで呼ぶ。</summary>
    public event Action? Answered;

    /// <summary>同梱の子プロセスの実行ファイル。各 OS の build スクリプトが、同梱の Mozc と同じフォルダー (appDirectory) に置く。</summary>
    internal static string HostPath(string appDirectory) =>
        Path.Combine(appDirectory, OperatingSystem.IsWindows() ? "MeltypePlugins.exe" : "meltype-plugins");

    /// <summary>onKey を呼べる (許可 input のある) プラグインがあるか。子プロセスがまだ起動していなければ false。</summary>
    public bool HooksKeys => _channel?.Calls(PluginCall.Key) == true;

    /// <summary>onKey を呼べるプラグインが、変換していないときも受け取るキー (説明の keys)。</summary>
    public IReadOnlyList<KeyShortcut> Keys => _channel?.Keys ?? [];

    /// <summary>プラグインの案内 (meltype.hint) をファイル名の順につないだもの。無ければ null。</summary>
    public string? Hint => _hints.Select(h => h.Text).OfType<string>().ToList() is { Count: > 0 } texts ? string.Join("　", texts) : null;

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

    /// <summary>押したキーで onKey を呼び、最初に動きを返したプラグインの動き。入力スレッドから呼び、<see cref="WaitMs"/> まで待つ。間に合わなければ null。</summary>
    public PluginKeyAction? Key(PluginKey key) =>
        Call(PluginCall.Key, id => new PluginRequest(id, PluginCall.Key) { Key = key })?.Action;

    /// <summary>確定する文字を onCommit で書き換えたもの。入力スレッドから呼び、<see cref="WaitMs"/> まで待つ。書き換えなかった・間に合わなければ null。</summary>
    public string? Commit(string text) =>
        Call(PluginCall.Commit, id => new PluginRequest(id, PluginCall.Commit) { Text = text })?.Text;

    /// <summary>
    /// プラグインのファイルか許可・設定が変わっていたら、子プロセスを起動し直す (ファイルが無くなったら終わらせる)。
    /// フォルダーを読むので、入力スレッドからは呼ばない (Core の起動時と、設定を読み直すタイマー)。
    /// </summary>
    public void Refresh()
    {
        var files = Files(_directory);
        Channel? old;
        lock (_gate)
        {
            if (files == _files) return;
            _files = files;
            _generation++;
            old = _channel;
            _channel = null;
            _enabled = files.Length > 0 && File.Exists(_hostPath);
            lock (_answerGate) _last = null;
        }
        _hints = [];
        old?.Dispose();
        // 子プロセスを同梱しないのは Android と、手元で組み立てたもの
        if (files.Length > 0 && !_enabled) Diagnostics.Log.Warn($"プラグインを動かす {Path.GetFileName(_hostPath)} が無いので、プラグインを使えません");
        // 最初の変換・キーで起動を待たないよう、先に起動しておく
        StartInBackground();
    }

    public void Dispose()
    {
        _worker.Dispose();
        Channel? channel;
        lock (_gate)
        {
            _enabled = false;
            _generation++;
            channel = _channel;
            _channel = null;
        }
        channel?.Dispose();
    }

    /// <summary>入力スレッドで、子プロセスに要求を送って答えを <see cref="WaitMs"/> まで待つ。子プロセスが起動していなければ、起動だけを頼んで null。</summary>
    private PluginResponse? Call(PluginCall call, Func<long, PluginRequest> request)
    {
        if (!_enabled) return null;
        if (_channel is not { } channel)
        {
            StartInBackground();
            return null;
        }
        if (!channel.Calls(call)) return null;
        var answer = channel.Ask(request(Interlocked.Increment(ref _sequence)));
        return answer.Wait(WaitMs) ? answer.Result : null;
    }

    /// <summary>ワーカーのスレッドで、子プロセスに変換の読みを問い合わせる。</summary>
    private void Ask(Query query)
    {
        if (Open() is not { } channel || !channel.Calls(PluginCall.Convert)) return;
        var answer = channel.Ask(new PluginRequest(query.Id, PluginCall.Convert) { Reading = query.Reading });
        if (!answer.Wait(AnswerMs))
        {
            Diagnostics.Log.Warn($"プラグインを動かすプロセスが {AnswerMs / 1000} 秒答えないので終了します");
            Close(channel);
            return;
        }
        if (answer.Result is not { } response) return;
        bool missed;
        lock (_gate)
        {
            if (_channel != channel) return;
            lock (_answerGate)
            {
                _last = new Answer(query.Reading, query.Id, response.Candidates);
                missed = _missed == query.Id;
            }
        }
        if (missed) Answered?.Invoke();
    }

    private void StartInBackground()
    {
        if (!_enabled || _channel is not null || Interlocked.Exchange(ref _starting, 1) == 1) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Open();
            Volatile.Write(ref _starting, 0);
        });
    }

    /// <summary>動いている子プロセス。無ければ起動して、プラグインを読み終えるまで待つ。起動できなければ null。入力スレッドからは呼ばない。</summary>
    private Channel? Open()
    {
        lock (_startGate)
        {
            long generation;
            lock (_gate)
            {
                if (!_enabled) return null;
                if (_channel is { } running) return running;
                generation = _generation;
            }
            if (Start() is not { } started) return null;
            lock (_gate)
            {
                // 起動している間に、ファイルが変わった・Meltype が終わったなら捨てる
                if (_generation == generation)
                {
                    _channel = started;
                    return started;
                }
            }
            started.Dispose();
            return null;
        }
    }

    /// <summary>子プロセスを起動し、プラグインを読み終えるまで待つ。起動できなければ null。</summary>
    private Channel? Start()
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
        Process process;
        try
        {
            process = Process.Start(info) ?? throw new Win32Exception("プラグインを動かすプロセスを起動できませんでした");
        }
        catch (Win32Exception ex)
        {
            Diagnostics.Log.Warn($"プラグインを動かす {Path.GetFileName(_hostPath)} を起動できませんでした: {ex.Message}");
            return null;
        }
        // 子プロセスのエラー出力 (落ちたときの .NET のスタックトレース) は、入力するプロセスのエラー出力 (IBus・fcitx5 のログ) に混ぜずに読み捨てる。
        // 落ちたことは終了コードでログに書く (Channel)
        process.ErrorDataReceived += static (_, _) => { };
        process.BeginErrorReadLine();
        var channel = new Channel(process, Received, Close);
        if (channel.Ready.Wait(AnswerMs) && channel.Ready.Result) return channel;
        if (!channel.Ready.IsCompleted) Diagnostics.Log.Warn($"プラグインを動かすプロセスが {AnswerMs / 1000} 秒答えないので終了します");
        channel.Dispose();
        return null;
    }

    /// <summary>子プロセスが終わった・答えなかった: 次の問い合わせで起動し直す。</summary>
    private void Close(Channel channel)
    {
        lock (_gate)
        {
            if (_channel == channel) _channel = null;
        }
        channel.Dispose();
    }

    /// <summary>子プロセスを読むスレッドで、届いた答えのログを書き、案内を覚える。案内が変わったら知らせる (表示し直す)。</summary>
    private void Received(PluginResponse response)
    {
        foreach (var error in response.Errors)
            Diagnostics.Log.Warn($"プラグイン {error.Plugin}: {error.Reason}{(error.Message is { } message ? $" {Diagnostics.Log.Text(message, _logTypedText())}" : "")}");
        foreach (var log in response.Logs)
            Diagnostics.Log.Info($"プラグイン {log.Plugin}: {Diagnostics.Log.Text(log.Message, _logTypedText())}");
        if (response.Hints.Count == 0) return;
        var hint = Hint;
        _hints = [.. _hints.Where(h => response.Hints.All(r => r.Plugin != h.Plugin)).Concat(response.Hints).OrderBy(h => h.Plugin, StringComparer.Ordinal)];
        // 間に合った onKey・onCommit の案内は、そのキーの表示に出るので、知らせるのは遅れて届いた案内 (Id 0) だけ
        if (Hint != hint && response.Id == 0) Answered?.Invoke();
    }

    /// <summary>プラグインのファイル (名前・大きさ・更新日時) と settings.json を 1 つの文字列にしたもの。プラグインが無ければ空。</summary>
    private static string Files(string directory)
    {
        try
        {
            if (!Directory.Exists(directory)) return "";
            var info = new DirectoryInfo(directory);
            var plugins = info.EnumerateFiles("*.js").OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => $"{f.Name}\t{f.Length}\t{f.LastWriteTimeUtc.Ticks}").ToList();
            if (plugins.Count == 0) return "";
            var config = new FileInfo(Path.Combine(directory, PluginConfig.FileName));
            return string.Join('\n', plugins.Append(config.Exists ? $"{config.Name}\t{config.Length}\t{config.LastWriteTimeUtc.Ticks}" : ""));
        }
        catch (Exception ex) when (DataFile.IsFileError(ex))
        {
            Diagnostics.Log.Warn($"プラグインのフォルダーを読めませんでした: {ex.Message}");
            return "";
        }
    }

    /// <summary>1 回の変換の問い合わせ。Id は問い合わせごとに違うので、同じ読みを続けて変換しても、そのたびにプラグインを動かす。</summary>
    private readonly record struct Query(string Reading, long Id);

    private sealed record Answer(string Reading, long Id, IReadOnlyList<string> Candidates);

    /// <summary>
    /// 1 つの子プロセスとのやり取り。要求は書くスレッドが順に書き、答えは読むスレッドが Id で要求に返す (子プロセスは答えを要求の順に返すとは限らない)。
    /// 子プロセスが終わったら、待っている要求に null を返す。
    /// </summary>
    private sealed class Channel : IDisposable
    {
        private readonly Process _process;
        private readonly Action<PluginResponse> _received;
        private readonly Action<Channel> _closed;
        private readonly BlockingCollection<string> _outgoing = [];
        private readonly ConcurrentDictionary<long, TaskCompletionSource<PluginResponse?>> _pending = [];
        private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile IReadOnlyList<PluginInfo> _plugins = [];
        private volatile bool _ended;

        public Channel(Process process, Action<PluginResponse> received, Action<Channel> closed)
        {
            _process = process;
            _received = received;
            _closed = closed;
            new Thread(Write) { IsBackground = true, Name = "プラグインに書く" }.Start();
            new Thread(Read) { IsBackground = true, Name = "プラグインを読む" }.Start();
        }

        /// <summary>プラグインを読み終えたら true、その前に子プロセスが終わったら false。</summary>
        public Task<bool> Ready => _ready.Task;

        public IReadOnlyList<KeyShortcut> Keys { get; private set; } = [];

        /// <summary>call を呼べるプラグインがあるか。</summary>
        public bool Calls(PluginCall call) => _plugins.Any(p => p.Calls.Contains(call));

        /// <summary>要求を送る。答えか、子プロセスが終わったら null を返す Task。</summary>
        public Task<PluginResponse?> Ask(PluginRequest request)
        {
            var answer = new TaskCompletionSource<PluginResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[request.Id] = answer;
            try
            {
                _outgoing.Add(JsonSerializer.Serialize(request, PluginJsonContext.Default.PluginRequest));
            }
            // 使わなくなった (Dispose)
            catch (InvalidOperationException)
            {
                _pending.TryRemove(request.Id, out _);
                answer.TrySetResult(null);
            }
            // 読むスレッドが待っている要求に null を返した後に入れた要求
            if (_ended && _pending.TryRemove(request.Id, out _)) answer.TrySetResult(null);
            return answer.Task;
        }

        public void Dispose()
        {
            _outgoing.CompleteAdding();
            try
            {
                if (!_process.HasExited) _process.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // Kill の前に終わった、またはほかのスレッドが終わらせた
            }
        }

        private void Write()
        {
            try
            {
                foreach (var line in _outgoing.GetConsumingEnumerable())
                {
                    _process.StandardInput.WriteLine(line);
                    _process.StandardInput.Flush();
                }
            }
            // 子プロセスが落ちていた
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
            }
        }

        private void Read()
        {
            try
            {
                while (_process.StandardOutput.ReadLine() is { } line)
                {
                    var response = JsonSerializer.Deserialize(line, PluginJsonContext.Default.PluginResponse);
                    if (response is null || response.Candidates is null || response.Errors is null || response.Logs is null || response.Hints is null)
                        throw new InvalidDataException("プラグインを動かすプロセスの答えに必要な項目がありません");
                    _received(response);
                    if (response.Plugins is { } plugins)
                    {
                        Keys = Shortcuts(plugins);
                        _plugins = plugins;
                        _ready.TrySetResult(true);
                    }
                    else if (_pending.TryRemove(response.Id, out var answer))
                    {
                        answer.TrySetResult(response);
                    }
                }
            }
            catch (JsonException)
            {
                Diagnostics.Log.Warn("プラグインを動かすプロセスから正しくない答えが届いたので終了します");
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException)
            {
                Diagnostics.Log.Warn($"プラグインを動かすプロセスの答えを読めませんでした: {ex.Message}");
            }
            // Meltype が終わらせた (Dispose) のでなく、プラグインを読み終えた後に終わったなら、落ちたことを書く
            var crashed = _ready.Task.IsCompleted && !_outgoing.IsAddingCompleted;
            _ended = true;
            _ready.TrySetResult(false);
            // 待っている要求に null を返す前に、ホストから外す (返した後の要求が、終わった子プロセスに来ないように)
            _closed(this);
            foreach (var id in _pending.Keys)
            {
                if (_pending.TryRemove(id, out var answer)) answer.TrySetResult(null);
            }
            if (crashed)
            {
                Diagnostics.Log.Warn(_process.WaitForExit(1000)
                    ? $"プラグインを動かすプロセスが終了しました (終了コード {_process.ExitCode})。次の変換・キーで起動し直します"
                    : "プラグインを動かすプロセスが答えを閉じました。次の変換・キーで起動し直します");
            }
            _process.Dispose();
        }

        /// <summary>プラグインが受け取るキー (説明の keys)。読めない書き方はログに書いて飛ばす。</summary>
        private static List<KeyShortcut> Shortcuts(IReadOnlyList<PluginInfo> plugins)
        {
            var keys = new List<KeyShortcut>();
            foreach (var plugin in plugins)
            {
                foreach (var key in plugin.Keys)
                {
                    if (KeyShortcut.TryParse(key, out var shortcut)) keys.Add(shortcut);
                    else Diagnostics.Log.Warn($"プラグイン {plugin.Plugin}: 説明の keys の \"{key}\" を読めないので飛ばします");
                }
            }
            return keys;
        }
    }
}
