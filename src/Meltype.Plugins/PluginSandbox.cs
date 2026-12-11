// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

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
/// プラグインのフォルダーの *.js を読み、変換の読みごとに 1 つずつ動かして候補を集める。
/// プラグインは JavaScript のインタープリター Jint で動かし、言語に組み込みのもの (Math・Date・JSON など) に、
/// console・localStorage (プラグインごとに保存する)・fetch (ネットに問い合わせる) を足す。
/// 壊すことができる操作 (ほかのプログラムを動かす・好きなファイルを書き換える・消す) は出さない。
/// .NET の型も JavaScript に出さない (Jint の AllowClr を使わない)。
/// プラグインのグローバルの値は、プロセスが終わるまで (ファイルを書き換えるまで) 残る。
/// </summary>
internal sealed class PluginSandbox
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
    // 1 つのプラグインが候補の一覧を埋め尽くさない数と、候補の一覧に出して読める長さ
    private const int MaxCandidates = 100;
    private const int MaxLength = 1000;
    // 1 回の呼び出しで console に書ける行。ループで書き続けても、Meltype のログ (meltype.log) がディスクを埋めない
    private const int MaxLogs = 100;
    // localStorage に置けるキーと値の文字数の合計 (ブラウザーの localStorage と同じくらい)。保存するファイルがディスクを埋めない
    private const int StorageQuota = 5_000_000;

    // fetch はクッキーを持たない (プラグインどうしで、ログインした状態などを分け合わない)。
    // 問い合わせられるのは同じ PC の中 (手元の LLM のサーバーなど) とインターネットだけで、LAN (ルーター・NAS など) には問い合わせない。
    // 接続する直前のアドレスで確かめる (名前を引いた後に LAN のアドレスに変える DNS もあるので、URL では確かめない)。
    // プロキシを通すと、プロキシの先のアドレスを確かめられないので、プロキシは使わない
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        UseCookies = false,
        UseProxy = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectCallback = Connect,
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
        MaxResponseContentBufferSize = MaxResponseBytes,
    };

    // console・localStorage・fetch を作る。C# の関数 (log・storage・request) は文字列だけをやり取りし、JavaScript の形にするのはここで行う
    private static readonly Prepared<Acornima.Ast.Script> Prelude = Engine.PrepareScript("""
        (function (log, storage, request) {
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
        })
        """, "meltype-prelude");

    // プラグインの返した値は、Jint の制限の中で JSON の文字列にしてから C# で読む。
    // 配列の要素を C# から読むと、要素の getter や Proxy のコードが制限の外 (時間の制限なし) で動くため。
    // convert は先に同期で呼び、同期で投げた例外の行番号を残す (async の中で投げると Promise の失敗になり、場所が分からない)
    private const string CallSource = "meltype";
    private static readonly Prepared<Acornima.Ast.Script> Call = Engine.PrepareScript("""
        (function (input) {
          if (typeof convert !== "function") throw new TypeError("convert(input) を定義してください");
          const finish = candidates => candidates == null ? null : JSON.stringify(candidates);
          const result = convert(input);
          return result instanceof Promise ? result.then(finish) : finish(result);
        })
        """, CallSource);

    private readonly List<Plugin> _plugins = [];
    private readonly object _runningGate = new();
    private string? _running;
    private long _runningSince;

    /// <summary>今動かしているプラグインのファイル名と、動かし始めてからの時間 (<see cref="TimeLimit"/> で止まらないプラグインを見つけるため)。</summary>
    public (string? Name, TimeSpan Elapsed) Running
    {
        get
        {
            lock (_runningGate) return (_running, _running is null ? TimeSpan.Zero : Stopwatch.GetElapsedTime(_runningSince));
        }
    }

    /// <summary>
    /// directory の *.js をファイル名の順に読み、上から実行する。localStorage は directory の storage に保存する。フォルダーが無ければ空。
    /// 返すのは、読めなかったプラグイン (文法の誤りなど) と、読み込みで書いたログ。
    /// </summary>
    public PluginResponse Load(string directory)
    {
        var errors = new List<PluginError>();
        var logs = new List<PluginLog>();
        IEnumerable<string> paths = Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*.js").Order(StringComparer.Ordinal) : [];
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            Start(name);
            var plugin = new Plugin(name, Path.Combine(directory, "storage", Path.GetFileNameWithoutExtension(name) + ".json"));
            var loaded = false;
            try
            {
                plugin.Load(Engine.PrepareScript(File.ReadAllText(path), name));
                loaded = true;
            }
            catch (Exception ex) when (ex is ScriptPreparationException or IOException or UnauthorizedAccessException)
            {
                errors.Add(new PluginError(name, $"読めませんでした: {ex.Message}", null));
            }
            // 上から実行したときのプラグインのコードの失敗 (型で分けられない理由は Run と同じ)
            catch (Exception ex)
            {
                errors.Add(Error(name, ex));
            }
            plugin.Finish(errors, logs);
            // 読めなかったプラグインは呼ばない
            if (loaded) _plugins.Add(plugin);
            else plugin.Dispose();
        }
        Start(null);
        return new PluginResponse([], errors, logs);
    }

    /// <summary>すべてのプラグインを動かす。失敗したプラグインの候補は出さず、ほかのプラグインは続ける。</summary>
    public PluginResponse Run(PluginRequest request)
    {
        var candidates = new List<string>();
        var errors = new List<PluginError>();
        var logs = new List<PluginLog>();
        foreach (var plugin in _plugins)
        {
            Start(plugin.Name);
            try
            {
                candidates.AddRange(plugin.Candidates(request));
            }
            // プラグインのコードから出る例外は型で分けられない (JavaScript の例外・Jint の制限のほか、Jint の中の ArgumentOutOfRangeException なども来る)。
            // どれもそのプラグインの失敗として Core に返し、Core がログに書く
            catch (Exception ex)
            {
                errors.Add(Error(plugin.Name, ex));
            }
            plugin.Finish(errors, logs);
        }
        Start(null);
        return new PluginResponse(candidates, errors, logs);
    }

    private void Start(string? name)
    {
        lock (_runningGate)
        {
            _running = name;
            _runningSince = Stopwatch.GetTimestamp();
        }
    }

    /// <summary>失敗の理由。プラグインが投げた例外の文は、読みが入っていることがあるので Message に分ける。</summary>
    private static PluginError Error(string name, Exception ex) => ex switch
    {
        // Call (ソース名 meltype) が投げた例外の文は、ここで書いたものか JSON.stringify のもので、読みは入らない
        JavaScriptException { Location.SourceFile: CallSource } js => new(name, js.Message, null),
        JavaScriptException js => new(name, $"例外 ({js.Location.Start.Line} 行目)", js.Message),
        // async の convert が投げた例外
        PromiseRejectedException rejected => new(name, "例外 (async)", rejected.RejectedValue.ToString()),
        // RegexMatchTimeoutException は TimeoutException を継ぐので先に分ける
        RegexMatchTimeoutException => new(name, $"正規表現が {TimeLimit.TotalSeconds} 秒を超えたので止めました", null),
        // OperationCanceledException は、時間内に終わらなかった async の convert (Candidates)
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

    private static async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = (await Dns.GetHostAddressesAsync(host, token).ConfigureAwait(false)).Where(a => !IsLocalNetwork(a)).ToArray();
        if (addresses.Length == 0) throw new HttpRequestException($"LAN のアドレスには問い合わせられません ({host})");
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

    private static string? Argument(JsValue[] arguments, int index) =>
        index < arguments.Length && arguments[index].IsString() ? arguments[index].AsString() : null;

    /// <summary>1 つのプラグイン。Jint のエンジンを持ち続け、グローバルの値を呼び出しのあいだ残す。</summary>
    private sealed class Plugin(string name, string storagePath) : IDisposable
    {
        private readonly Engine _engine = new(Limit);
        private readonly List<string> _logs = [];
        private JsValue _call = JsValue.Undefined;
        private Dictionary<string, string> _storage = [];
        private long _storageSize;
        private bool _storageChanged;
        private PluginError? _storageError;
        private long _deadline;

        public string Name { get; } = name;

        public void Dispose() => _engine.Dispose();

        public void Load(Prepared<Acornima.Ast.Script> script)
        {
            ReadStorage();
            _deadline = Deadline();
            _engine.Invoke(_engine.Evaluate(Prelude),
                Function("log", Log), Function("storage", Storage), Function("request", Request));
            _engine.Execute(script);
            _call = _engine.Evaluate(Call);
        }

        public List<string> Candidates(PluginRequest request)
        {
            _deadline = Deadline();
            var input = new JsObject(_engine);
            input.Set("reading", request.Reading);
            var result = _engine.Invoke(_call, input);
            // async の convert は、呼び出しの残りの時間まで Promise の続きを動かす (時間内に終わらなければ OperationCanceledException)
            using var timeout = new CancellationTokenSource(RemainingMs());
            var json = result.UnwrapIfPromise(timeout.Token);
            if (!json.IsString()) return [];
            string?[] values;
            try
            {
                values = JsonSerializer.Deserialize(json.AsString(), SandboxJsonContext.Default.StringArray) ?? [];
            }
            catch (JsonException)
            {
                throw new InvalidDataException("convert(input) は文字列の配列か null (async なら、それを返す Promise) を返してください");
            }
            if (values.Length > MaxCandidates) throw new InvalidDataException($"候補は {MaxCandidates} 個までにしてください");
            if (values.Any(v => v is not { Length: > 0 and <= MaxLength } || v.Any(char.IsControl)))
                throw new InvalidDataException($"候補は 1〜{MaxLength} 文字で、改行などの制御文字を含まない文字列にしてください");
            return [.. values.OfType<string>()];
        }

        /// <summary>1 回の呼び出しの後: 書いたログを渡し、変えた localStorage を保存する。</summary>
        public void Finish(List<PluginError> errors, List<PluginLog> logs)
        {
            logs.AddRange(_logs.Select(message => new PluginLog(Name, message)));
            _logs.Clear();
            if (_storageError is { } error) errors.Add(error);
            _storageError = null;
            if (!_storageChanged) return;
            _storageChanged = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(storagePath)!);
                // 書いている途中で落ちても前のファイルを残すよう、別の名前に書いてから置き換える
                var temporary = storagePath + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(_storage, SandboxJsonContext.Default.DictionaryStringString));
                File.Move(temporary, storagePath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(new PluginError(Name, $"localStorage を保存できませんでした: {ex.Message}", null));
            }
        }

        private ClrFunction Function(string functionName, Func<JsValue[], JsValue> body) =>
            new(_engine, functionName, (_, arguments) => body(arguments), 0, PropertyFlag.Configurable);

        private static long Deadline() => Environment.TickCount64 + (long)TimeLimit.TotalMilliseconds;

        private int RemainingMs() => (int)Math.Clamp(_deadline - Environment.TickCount64, 0, int.MaxValue);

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
                if (File.Exists(storagePath))
                    _storage = JsonSerializer.Deserialize(File.ReadAllText(storagePath), SandboxJsonContext.Default.DictionaryStringString) ?? [];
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
                using var response = Http.Send(message, timeout.Token);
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

internal sealed record FetchResponse(int Status, string StatusText, string Url, Dictionary<string, string> Headers, string Body);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(string?[]))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(FetchResponse))]
internal sealed partial class SandboxJsonContext : JsonSerializerContext;
