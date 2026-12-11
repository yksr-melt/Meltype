// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Jint;
using Jint.Native;
using Jint.Runtime;
using Jint.Runtime.Descriptors;
using Jint.Runtime.Interop;
using Meltype.Conversion.Utility;

namespace Meltype.Plugins;

/// <summary>
/// 1 つのプラグイン。JavaScript のインタープリター Jint のエンジンを持ち続け、グローバルの値を呼び出しのあいだ残す。
/// 言語に組み込みのもの (Math・Date・JSON など) に、meltype (設定の値と案内)・console・localStorage (プラグインごとに保存する)・fetch を足す。
/// 壊すことができる操作 (ほかのプログラムを動かす・好きなファイルを書き換える・消す) と .NET の型 (Jint の AllowClr) は出さない。
/// 呼び出しはこのプラグインのスレッドで順に動かす (Jint のエンジンは同時に 1 つのスレッドからしか使えない)。
/// プラグインごとにスレッドを分けるので、1 つのプラグインが fetch を待っている間も、ほかのプラグインは動く。
/// </summary>
internal sealed class Plugin : IDisposable
{
    /// <summary>
    /// 1 回の呼び出し (読み込みを含む) の限度。ネットの API の答えを待てる長さで、終わらないループは止める。
    /// Core は Space で答えを 50ms しか待たないが、遅れた答えも届いたときに候補に足す (PluginHost.Answered)。
    /// </summary>
    public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(5);
    // 1 回の呼び出しで割り当てるメモリの合計 (捨てたものも数える)。ネットの答え (MaxResponseBytes) を読んで JSON にできる量で、
    // 割り当て続けるプラグインが PC のメモリを使い込まない量
    private const long MemoryLimit = 256 * 1024 * 1024;
    private const int MaxResponseBytes = 16 * 1024 * 1024;
    // プラグインのスレッドのスタック。StackGuard がスタックの残りを確かめる間に、普通のスレッド (Windows は 1MB) では使い切ることがある
    private const int StackSize = 16 * 1024 * 1024;
    // 1 つのプラグインが候補の一覧を埋め尽くさない数と、候補の一覧に出して読める長さ
    private const int MaxCandidates = 100;
    private const int MaxLength = 1000;
    // onKey の keys は、1 文字ずつ打ったことにして変換するので、キーの処理が長くならない数にする
    private const int MaxKeys = 100;
    // onKey の insert と onCommit で入れる文字 (定型文くらいの長さ)
    private const int MaxText = 10_000;
    // 変換中の表示の案内の行に出せる長さ
    private const int MaxHint = 100;
    // 1 回の呼び出しで console に書ける行。ループで書き続けても、Meltype のログ (meltype.log) がディスクを埋めない
    private const int MaxLogs = 100;
    // localStorage に置けるキーと値の文字数の合計 (ブラウザーの localStorage と同じくらい)。保存するファイルがディスクを埋めない
    private const int StorageQuota = 5_000_000;

    // fetch はクッキーを持たない (プラグインどうしで、ログインした状態などを分け合わない)。
    // 許可 lan の無いプラグインが問い合わせられるのは、同じ PC の中 (手元の LLM のサーバーなど) とインターネットだけで、LAN (ルーター・NAS など) には問い合わせない。
    // 接続する直前のアドレスで確かめる (名前を引いた後に LAN のアドレスに変える DNS もあるので、URL では確かめない)。
    // プロキシを通すと、プロキシの先のアドレスを確かめられないので、プロキシは使わない
    private static readonly HttpClient Internet = Client(allowLan: false);
    private static readonly HttpClient WithLan = Client(allowLan: true);

    // meltype・console・localStorage・fetch を作り、フックを呼ぶ関数を返す。C# の関数 (log・storage・request) は文字列だけをやり取りし、JavaScript の形にするのはここで行う。
    // フックの返した値と meltype.hint は、Jint の制限の中で JSON の文字列にしてから C# で読む。
    // 配列の要素を C# から読むと、要素の getter や Proxy のコードが制限の外 (時間の制限なし) で動くため。
    // フックは先に同期で呼び、同期で投げた例外の行番号を残す (async の中で投げると Promise の失敗になり、場所が分からない)
    private const string PreludeSource = "meltype";
    private static readonly Prepared<Acornima.Ast.Script> Prelude = Engine.PrepareScript("""
        (function (log, storage, request, settings) {
          const text = value => {
            if (typeof value === "string") return value;
            try { return JSON.stringify(value) ?? String(value); } catch { return String(value); }
          };
          const write = (...values) => log(values.map(text).join(" "));
          globalThis.console = { log: write, info: write, warn: write, error: write, debug: write };
          globalThis.localStorage = {
            getItem: key => storage("get", String(key)),
            setItem: (key, value) => { storage("set", String(key), String(value)); },
            removeItem: key => { storage("remove", String(key)); },
            clear: () => { storage("clear"); },
            key: index => JSON.parse(storage("keys"))[index] ?? null,
            get length() { return JSON.parse(storage("keys")).length; },
          };
          globalThis.fetch = async (resource, options = {}) => {
            const headerValues = Object.fromEntries(Object.entries(options.headers ?? {}).map(([name, value]) => [name, String(value)]));
            const response = JSON.parse(request(String(resource), String(options.method ?? "GET"),
              JSON.stringify(headerValues), options.body == null ? null : String(options.body)));
            const headers = new Map(Object.entries(response.headers));
            return {
              ok: response.status >= 200 && response.status < 300,
              status: response.status,
              statusText: response.statusText,
              url: response.url,
              headers: { get: name => headers.get(String(name).toLowerCase()) ?? null, has: name => headers.has(String(name).toLowerCase()) },
              text: async () => response.body,
              json: async () => JSON.parse(response.body),
            };
          };
          const meltype = { settings: JSON.parse(settings), hint: null };
          globalThis.meltype = meltype;
          // name が null なら、フックを呼ばずに meltype.hint だけを返す (読み込んだ後)
          return function (name, input) {
            const finish = value => JSON.stringify({ value: value === undefined ? null : value, hint: meltype.hint == null ? null : String(meltype.hint) });
            if (name === null) return finish(null);
            const hook = globalThis[name];
            if (typeof hook !== "function") throw new TypeError(name + "(input) を定義してください");
            const result = hook(input);
            return result instanceof Promise ? result.then(finish) : finish(result);
          };
        })
        """, PreludeSource);

    private static readonly Dictionary<string, PluginCall> Hooks = new()
    {
        ["convert"] = PluginCall.Convert,
        ["onKey"] = PluginCall.Key,
        ["onCommit"] = PluginCall.Commit,
    };

    private readonly string _source;
    private readonly PluginManifest _manifest;
    private readonly IReadOnlyList<string> _allowed;
    private readonly string _settings;
    private readonly string _storagePath;
    private readonly HttpClient _http;
    private readonly BlockingCollection<Action> _work = [];
    private readonly Thread _thread;
    private int _queued;
    private long _since;
    // ここから下は、このプラグインのスレッドだけが使う
    private readonly Engine _engine = new(Limit);
    private readonly List<string> _logs = [];
    private JsValue _call = JsValue.Undefined;
    private Dictionary<string, string> _storage = [];
    private long _storageSize;
    private bool _storageChanged;
    private PluginError? _storageError;
    private long _deadline;

    /// <param name="name">ファイル名。</param>
    /// <param name="config">設定アプリで決めた許可と設定の値。無ければ、許可の要る関数は呼ばず、設定は既定の値。</param>
    /// <param name="storagePath">localStorage を保存するファイル。</param>
    public Plugin(string name, string source, PluginManifest manifest, PluginConfig? config, string storagePath)
    {
        Name = name;
        _source = source;
        _manifest = manifest;
        _allowed = manifest.Allowed(config);
        _settings = manifest.SettingsJson(config);
        _storagePath = storagePath;
        _http = _allowed.Contains(PluginManifest.Lan) ? WithLan : Internet;
        _thread = new Thread(Loop, StackSize) { IsBackground = true, Name = name };
        _thread.Start();
    }

    public string Name { get; }

    /// <summary>呼べる関数。許可の要る onKey・onCommit は、許可 input があるときだけ。読み込むまでは空。</summary>
    public IReadOnlyList<PluginCall> Calls { get; private set; } = [];

    /// <summary>変換していないときも onKey で受け取るキー (説明の keys)。</summary>
    public IReadOnlyList<string> Keys => Calls.Contains(PluginCall.Key) ? _manifest.Keys : [];

    /// <summary>呼び出しを動かしている・待たせているか。</summary>
    public bool Busy => Volatile.Read(ref _queued) > 0;

    /// <summary>今の呼び出しを動かし始めてからの時間 (<see cref="TimeLimit"/> で止まらないプラグインを見つけるため)。動かしていなければ 0。</summary>
    public TimeSpan Elapsed => Volatile.Read(ref _since) is var since and > 0 ? Stopwatch.GetElapsedTime(since) : TimeSpan.Zero;

    /// <summary>このプラグインを呼ばなくなった: 待たせている呼び出しを動かしたら、スレッドを終わらせてエンジンを捨てる。</summary>
    public void Dispose() => _work.CompleteAdding();

    /// <summary>プラグインを上から実行する。失敗したら Failed (このプラグインは呼ばない)。</summary>
    public Task<Outcome> Load() => Run(() =>
    {
        var outcome = new Outcome(Name);
        try
        {
            ReadStorage();
            _deadline = Deadline();
            _call = _engine.Invoke(_engine.Evaluate(Prelude),
                Function("log", Log), Function("storage", Storage), Function("request", Request), _settings);
            _engine.Execute(Engine.PrepareScript(_source, Name));
            var defined = _engine.Evaluate("""["convert", "onKey", "onCommit"].filter(name => typeof globalThis[name] === "function").join(",")""").AsString();
            Calls = [.. defined.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(hook => Hooks[hook])
                .Where(call => call == PluginCall.Convert || _allowed.Contains(PluginManifest.Input))];
            using var answer = JsonDocument.Parse(_engine.Invoke(_call, JsValue.Null, JsValue.Undefined).AsString());
            return outcome with { Hint = new PluginHint(Name, Shorten(answer.RootElement.GetProperty("hint").GetString())) };
        }
        catch (ScriptPreparationException ex)
        {
            outcome.Errors.Add(new PluginError(Name, $"読めませんでした: {ex.Message}", null));
        }
        // 上から実行したときのプラグインのコードの失敗 (型で分けられない理由は Call と同じ)
        catch (Exception ex)
        {
            outcome.Errors.Add(Error(Name, ex));
        }
        return outcome with { Failed = true };
    });

    /// <summary>request の関数を呼ぶ。失敗しても例外にせず、Outcome の Errors に入れる。</summary>
    public Task<Outcome> Call(PluginRequest request) => Run(() =>
    {
        var outcome = new Outcome(Name);
        try
        {
            _deadline = Deadline();
            var input = new JsObject(_engine);
            switch (request.Call)
            {
                case PluginCall.Convert:
                    input.Set("reading", request.Reading);
                    break;
                case PluginCall.Key when request.Key is { } key:
                    input.Set("key", key.Key);
                    input.Set("shift", key.Shift);
                    input.Set("ctrl", key.Ctrl);
                    input.Set("alt", key.Alt);
                    input.Set("meta", key.Meta);
                    input.Set("composing", key.Composing);
                    break;
                case PluginCall.Commit:
                    input.Set("text", request.Text);
                    break;
            }
            var hook = Hooks.First(h => h.Value == request.Call).Key;
            var result = _engine.Invoke(_call, hook, input);
            // async のフックは、呼び出しの残りの時間まで Promise の続きを動かす (時間内に終わらなければ OperationCanceledException)
            using var timeout = new CancellationTokenSource(RemainingMs());
            using var document = JsonDocument.Parse(result.UnwrapIfPromise(timeout.Token).AsString());
            var value = document.RootElement.GetProperty("value");
            outcome = outcome with { Hint = new PluginHint(Name, Shorten(document.RootElement.GetProperty("hint").GetString())) };
            outcome = request.Call switch
            {
                PluginCall.Convert => outcome with { Candidates = Candidates(value) },
                PluginCall.Key => outcome with { Action = Action(value) },
                _ => outcome with { Text = Text(value, "onCommit(input) は文字列か null を返してください") },
            };
        }
        // プラグインのコードから出る例外は型で分けられない (JavaScript の例外・Jint の制限のほか、Jint の中の ArgumentOutOfRangeException なども来る)。
        // どれもそのプラグインの失敗として Core に返し、Core がログに書く
        catch (Exception ex)
        {
            outcome.Errors.Add(Error(Name, ex));
            outcome = outcome with { Failed = true };
        }
        return outcome;
    });

    private Task<Outcome> Run(Func<Outcome> call)
    {
        var done = new TaskCompletionSource<Outcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Increment(ref _queued);
        _work.Add(() =>
        {
            var outcome = call();
            Finish(outcome);
            done.SetResult(outcome);
        });
        return done.Task;
    }

    private void Loop()
    {
        foreach (var work in _work.GetConsumingEnumerable())
        {
            Volatile.Write(ref _since, Stopwatch.GetTimestamp());
            work();
            Volatile.Write(ref _since, 0);
            Interlocked.Decrement(ref _queued);
        }
        _engine.Dispose();
        _work.Dispose();
    }

    private static List<string> Candidates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return [];
        const string Usage = "convert(input) は文字列の配列か null (async なら、それを返す Promise) を返してください";
        if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String)) throw new InvalidDataException(Usage);
        List<string> candidates = [.. value.EnumerateArray().Select(v => v.GetString()!)];
        if (candidates.Count > MaxCandidates) throw new InvalidDataException($"候補は {MaxCandidates} 個までにしてください");
        if (candidates.Any(v => v is not { Length: > 0 and <= MaxLength } || v.Any(char.IsControl)))
            throw new InvalidDataException($"候補は 1〜{MaxLength} 文字で、改行などの制御文字を含まない文字列にしてください");
        return candidates;
    }

    private static PluginKeyAction? Action(JsonElement value)
    {
        const string Usage = "onKey(input) は null・false・{ keys: \"文字\" }・{ insert: \"文字\" } のどれかを返してください";
        switch (value.ValueKind)
        {
            case JsonValueKind.Null:
                return null;
            case JsonValueKind.False:
                return new PluginKeyAction(Ignore: true);
            case JsonValueKind.Object when value.EnumerateObject().Count() == 1 && value.TryGetProperty("keys", out var keys):
                var typed = Text(keys, Usage)!;
                if (typed.Length is 0 or > MaxKeys || typed.Any(char.IsControl)) throw new InvalidDataException($"keys は 1〜{MaxKeys} 文字で、制御文字を含まない文字列にしてください");
                return new PluginKeyAction(Keys: typed);
            case JsonValueKind.Object when value.EnumerateObject().Count() == 1 && value.TryGetProperty("insert", out var insert):
                return new PluginKeyAction(Insert: Text(insert, Usage));
            default:
                throw new InvalidDataException(Usage);
        }
    }

    /// <summary>入れる文字 (onKey の insert・onCommit)。改行とタブのほかの制御文字は使えない。</summary>
    private static string? Text(JsonElement value, string usage)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String) throw new InvalidDataException(usage);
        var text = value.GetString()!;
        if (text.Length > MaxText || text.Any(c => char.IsControl(c) && c is not ('\n' or '\t')))
            throw new InvalidDataException($"入れる文字は {MaxText} 文字までで、改行とタブのほかの制御文字を含まない文字列にしてください");
        return text;
    }

    /// <summary>案内の行に出す形: 制御文字は空白にし、長ければ切る。</summary>
    private static string? Shorten(string? hint)
    {
        if (string.IsNullOrEmpty(hint)) return null;
        var text = string.Concat(hint.Select(c => char.IsControl(c) ? ' ' : c));
        return text.Length > MaxHint ? text[..MaxHint] + "…" : text;
    }

    /// <summary>1 回の呼び出しの後: 書いたログを渡し、変えた localStorage を保存する。</summary>
    private void Finish(Outcome outcome)
    {
        outcome.Logs.AddRange(_logs.Select(message => new PluginLog(Name, message)));
        _logs.Clear();
        if (_storageError is { } error) outcome.Errors.Add(error);
        _storageError = null;
        if (!_storageChanged) return;
        _storageChanged = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_storagePath)!);
            // 書いている途中で落ちても前のファイルを残すよう、別の名前に書いてから置き換える
            var temporary = _storagePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_storage, SandboxJsonContext.Default.DictionaryStringString));
            File.Move(temporary, _storagePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            outcome.Errors.Add(new PluginError(Name, $"localStorage を保存できませんでした: {ex.Message}", null));
        }
    }

    /// <summary>失敗の理由。プラグインが投げた例外の文は、打った文字が入っていることがあるので Message に分ける。</summary>
    private static PluginError Error(string name, Exception ex) => ex switch
    {
        // Prelude (ソース名 meltype) が投げた例外の文は、ここで書いたものか JSON.stringify のもので、打った文字は入らない
        JavaScriptException { Location.SourceFile: PreludeSource } js => new(name, js.Message, null),
        JavaScriptException js => new(name, $"例外 ({js.Location.Start.Line} 行目)", js.Message),
        // async のフックが投げた例外
        PromiseRejectedException rejected => new(name, "例外 (async)", rejected.RejectedValue.ToString()),
        // RegexMatchTimeoutException は TimeoutException を継ぐので先に分ける
        RegexMatchTimeoutException => new(name, $"正規表現が {TimeLimit.TotalSeconds} 秒を超えたので止めました", null),
        // OperationCanceledException は、時間内に終わらなかった async のフック (Call)
        TimeoutException or OperationCanceledException => new(name, $"{TimeLimit.TotalSeconds} 秒を超えたので止めました", null),
        MemoryLimitExceededException => new(name, $"1 回にメモリを {MemoryLimit / 1024 / 1024}MB より多く使ったので止めました", null),
        InsufficientExecutionStackException => new(name, "再帰が深すぎるので止めました", null),
        InvalidDataException => new(name, ex.Message, null),
        _ => new(name, $"失敗しました ({ex.GetType().Name})", ex.Message),
    };

    private static void Limit(Options options)
    {
        options.TimeoutInterval(TimeLimit);
        options.LimitMemory(MemoryLimit);
        // 正規表現には TimeoutInterval が効かない (Jint の既定は 10 秒) ので、同じ長さにする
        options.Constraints.RegexTimeout = TimeLimit;
        options.Constraint(new StackGuard());
    }

    private ClrFunction Function(string functionName, Func<JsValue[], JsValue> body) =>
        new(_engine, functionName, (_, arguments) => body(arguments), 0, PropertyFlag.Configurable);

    private static long Deadline() => Environment.TickCount64 + (long)TimeLimit.TotalMilliseconds;

    private int RemainingMs() => (int)Math.Clamp(_deadline - Environment.TickCount64, 0, int.MaxValue);

    private static string? Argument(JsValue[] arguments, int index) =>
        index < arguments.Length && arguments[index].IsString() ? arguments[index].AsString() : null;

    private JsValue Log(JsValue[] arguments)
    {
        if (_logs.Count < MaxLogs)
        {
            var message = Argument(arguments, 0) ?? "";
            _logs.Add(message.Length > MaxLength ? message[..MaxLength] + "…" : message);
        }
        else if (_logs.Count == MaxLogs)
        {
            _logs.Add($"(1 回に書けるのは {MaxLogs} 行までなので、残りは省きました)");
        }
        return JsValue.Undefined;
    }

    private JsValue Storage(JsValue[] arguments)
    {
        var key = Argument(arguments, 1) ?? "";
        switch (Argument(arguments, 0))
        {
            case "get":
                return _storage.TryGetValue(key, out var stored) ? new JsString(stored) : JsValue.Null;
            case "set":
                var value = Argument(arguments, 2) ?? "";
                var size = _storageSize - (_storage.TryGetValue(key, out var old) ? key.Length + old.Length : 0) + key.Length + value.Length;
                if (size > StorageQuota)
                    throw new JavaScriptException(_engine.Intrinsics.Error, $"QuotaExceededError: localStorage に置けるのは {StorageQuota:N0} 文字までです");
                _storage[key] = value;
                _storageSize = size;
                _storageChanged = true;
                return JsValue.Undefined;
            case "remove":
                if (_storage.Remove(key, out var removed))
                {
                    _storageSize -= key.Length + removed.Length;
                    _storageChanged = true;
                }
                return JsValue.Undefined;
            case "clear":
                _storageChanged |= _storage.Count > 0;
                _storage.Clear();
                _storageSize = 0;
                return JsValue.Undefined;
            case "keys":
                return JsonSerializer.Serialize([.. _storage.Keys], SandboxJsonContext.Default.StringArray);
            default:
                throw new JavaScriptException(_engine.Intrinsics.TypeError, "storage の使い方が違います");
        }
    }

    private void ReadStorage()
    {
        try
        {
            if (File.Exists(_storagePath))
                _storage = JsonSerializer.Deserialize(File.ReadAllText(_storagePath), SandboxJsonContext.Default.DictionaryStringString) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // 読めないファイルは上書きせずに残す (空から始めて、変えたときに書き直す)
            _storageError = new PluginError(Name, $"localStorage を読めなかったので、空から始めます: {ex.Message}", null);
        }
        _storageSize = _storage.Sum(p => (long)p.Key.Length + p.Value.Length);
    }

    /// <summary>fetch の中身。http・https に問い合わせ、答えを JSON の文字列にする。失敗したら JavaScript の TypeError (ブラウザーの fetch と同じ)。</summary>
    private JsValue Request(JsValue[] arguments)
    {
        if (!Uri.TryCreate(Argument(arguments, 0), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new JavaScriptException(_engine.Intrinsics.TypeError, "fetch に使えるのは http・https の URL だけです");
        try
        {
            using var message = new HttpRequestMessage(new HttpMethod(Argument(arguments, 1) ?? "GET"), uri);
            if (Argument(arguments, 3) is { } body) message.Content = new StringContent(body, Encoding.UTF8);
            foreach (var (header, value) in JsonSerializer.Deserialize(Argument(arguments, 2) ?? "{}", SandboxJsonContext.Default.DictionaryStringString) ?? [])
            {
                if (message.Headers.TryAddWithoutValidation(header, value) || message.Content is not { } content) continue;
                content.Headers.Remove(header);
                content.Headers.TryAddWithoutValidation(header, value);
            }
            // 呼び出しの残りの時間だけ待つ (ネットを待っている間は Jint の時間の制限が効かない)
            using var timeout = new CancellationTokenSource(RemainingMs());
            using var response = _http.Send(message, timeout.Token);
            var text = response.Content.ReadAsStringAsync(timeout.Token).GetAwaiter().GetResult();
            var headers = response.Headers.Concat(response.Content.Headers)
                .GroupBy(h => h.Key.ToLowerInvariant())
                .ToDictionary(g => g.Key, g => string.Join(", ", g.SelectMany(h => h.Value)));
            return JsonSerializer.Serialize(new FetchResponse((int)response.StatusCode, response.ReasonPhrase ?? "", (response.RequestMessage?.RequestUri ?? uri).ToString(), headers, text),
                SandboxJsonContext.Default.FetchResponse);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException or FormatException or JsonException or ArgumentException)
        {
            throw new JavaScriptException(_engine.Intrinsics.TypeError, $"fetch に失敗しました: {(ex is OperationCanceledException ? "時間内に答えがありませんでした" : ex.Message)}");
        }
    }

    private static HttpClient Client(bool allowLan) => new(new SocketsHttpHandler
    {
        UseCookies = false,
        UseProxy = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectCallback = (context, token) => Connect(context, allowLan, token),
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
        MaxResponseContentBufferSize = MaxResponseBytes,
    };

    private static async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, bool allowLan, CancellationToken token)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = (await Dns.GetHostAddressesAsync(host, token).ConfigureAwait(false)).Where(a => allowLan || !IsLocalNetwork(a)).ToArray();
        if (addresses.Length == 0) throw new HttpRequestException($"LAN のアドレスには問い合わせられません ({host})。説明の permissions に \"lan\" を書き、設定アプリで許可してください");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, token).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>LAN のアドレスか。ループバック (同じ PC) は含まない。VPN (Tailscale など) が使う 100.64.0.0/10 と、マルチキャスト・使わないアドレスも含む。</summary>
    private static bool IsLocalNetwork(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal || address.IsIPv6Multicast || address.Equals(IPAddress.IPv6Any);
        var b = address.GetAddressBytes();
        return b[0] is 0 or 10 or >= 224
            || (b[0] == 100 && b[1] is >= 64 and < 128)
            || (b[0] == 169 && b[1] == 254)
            || (b[0] == 172 && b[1] is >= 16 and < 32)
            || (b[0] == 192 && b[1] == 168);
    }

    /// <summary>
    /// スタックの残りが少なくなったら止める。Jint の再帰の制限 (LimitRecursion) は関数の呼び出しだけを数え、valueOf・getter・Proxy・yield* を通る再帰は数えないので、
    /// スタックを使い切ってプロセスごと落ちる (.NET の StackOverflow は捕まえられない)。Jint が制限を確かめるたびに、スタックの残りを確かめる。
    /// </summary>
    private sealed class StackGuard : Constraint
    {
        public override void Check()
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new InsufficientExecutionStackException();
        }

        public override void Reset()
        {
        }
    }
}

/// <summary>1 回の呼び出しの結果。Failed は、例外で終わった (読み込みなら、このプラグインは呼ばない)。</summary>
internal sealed record Outcome(string Plugin)
{
    public bool Failed { get; init; }
    public IReadOnlyList<string> Candidates { get; init; } = [];
    public PluginKeyAction? Action { get; init; }
    public string? Text { get; init; }
    public PluginHint? Hint { get; init; }
    public List<PluginError> Errors { get; } = [];
    public List<PluginLog> Logs { get; } = [];
}

internal sealed record FetchResponse(int Status, string StatusText, string Url, Dictionary<string, string> Headers, string Body);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(string?[]))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(FetchResponse))]
internal sealed partial class SandboxJsonContext : JsonSerializerContext;
