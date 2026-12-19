// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Meltype.Libraries.Lexicon;

namespace Meltype.Conversion.Engines;

/// <summary>
/// Zenzai (azooKey のニューラルかな漢字変換モデル zenz) で変換する。モデルは llama.cpp の llama-server を別のプロセスで動かして使う。
///
/// 読み (ひらがな) をカタカナにして、zenz v3 系の入力の形 (U+EE02 文脈 U+EE00 読み U+EE01) で llama-server の /completion に頼み、
/// 貪欲に生成した文字列を変換結果にする。サーバーが無い・起動できない・応答しないときは null を返すので、呼び出し側で別の変換エンジンを使う。
/// 起動はバックグラウンドで行い、準備できるまでの変換は待たずに null を返す。
/// 答えは、Mozc の文節ごとの候補でつなげて作れるときだけ、その文節に分けて返す (<see cref="MozcConverter.BuildNow"/>)。
/// 作れない答え (モデルが読みに無いものを続けた・読みを英字に書き換えた: はーどうぇ → ハードウェアウェア、ざい → Zei) は使わない。
/// </summary>
internal sealed partial class ZenzaiConverter : IKanjiConverter, IDisposable
{
    private const char InputMark = '';
    private const char OutputMark = '';
    private const char ContextMark = '';
    private static readonly SearchValues<char> OutputBoundaries = SearchValues.Create("\uEE00\uEE01\uEE02\uEE03\uEE04\uEE05\uEE06\uEE07\uEE08\n");
    private const int StartTimeoutMs = 30000;
    private const int MaxReading = 80;

    // ワーカーで待つ時間。入力は止めないので、CPU だけで計算する PC でも答えが届く長さにする (Space で待つのは ConversionRequest.Deadline まで)
    private const int DefaultTimeoutMs = 1500;
    private const int MaxCache = 256;

    /// <summary>
    /// 前の文脈が無いときに代わりに渡す文脈。文脈なしの入力はモデルの学習データにほとんど無く、迷う (きょう → 強 / 今 / 鏡 / 京 がほぼ同じ確率 0.13、
    /// 答えは 強)。文の始まりの合図の「。」を前に置くと、ふつうの読みに寄る (きょう → 今日 0.65、あした → 明日 0.88、しごと → 仕事 0.97。実測)。
    /// 「「」「これは」「私は」も試したが、「。」がいちばん偏らない (これは だと はし → 箸 のように名詞に寄る)。
    /// </summary>
    internal const string NeutralContext = "。";

    private readonly string _serverPath;
    private readonly string _modelPath;
    private readonly int _timeoutMs;
    private readonly Uri? _fixedEndpoint;
    private readonly object _gate = new();
    // 読み (文脈つき) → 答え。null は答えが無かった読み (失敗した)。控えに無い読みは、まだ答えていない (頼んでいる途中か、まだ頼んでいない)。
    // 答えが無かった読みは頼み直さない。頼み直すと、答えを待つライブ変換の表示 (ZenzaiUse.Require) に知らせるたびに再描画が同じ読みを頼み、
    // 同じ失敗 (温度 0 なので、捨てる答え (Clean) は毎回同じ) が続いて諦めてしまう。一時的な失敗でも、その読みは Mozc の答えを使う
    // 答えは、Mozc の候補で作った文節の並び
    private readonly Dictionary<string, IReadOnlyList<ConversionClause>?> _cache = new(StringComparer.Ordinal);
    // 読み (文脈つき) → Mozc が答えなかったので文節に分けられなかった llama-server の答え。次に頼まれたら推論せずに文節に分け直す
    // (控えないと、Mozc が答えない間 (起動の途中・失敗が続いて休む 1 分間)、知らせるたびの再描画が同じ読みを推論させ続ける)
    private readonly Dictionary<string, string> _unbuilt = new(StringComparer.Ordinal);
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private AuthenticationHeaderValue? _authorization;
    private Process? _process;
    private Uri? _endpoint;
    private Task? _starting;
    private bool _ready;
    private volatile bool _disposed;
    private volatile int _failures;
    private volatile bool _hasAnswered;
    private readonly LatestRequestWorker<LiveRequest> _worker;
    private readonly MozcConverter _mozc;

    // 打鍵が続く間は最後の読みだけを推論する (CPU で計算するので、推論が積み重ならないように)
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(60);

    private readonly TimeProvider _time;
    // 応答が遅かった (CPU の負荷が高いなど) ときは、しばらく使わず Mozc に任せる。
    internal static readonly TimeSpan Pause = TimeSpan.FromSeconds(5);
    // 休み始めた時刻 (_time.GetTimestamp。休んだことが無ければ 0)
    private long _pausedAt;
    // 続けて間に合わなくなった最初の時刻 (_time.GetTimestamp。間に合えば 0)。_gate の中で読み書きする
    private long _timingOutSince;

    /// <summary>
    /// 間に合わないのがこの時間続いたら諦める (接続だけ受けて答えなくなった llama-server を作り直す: issue #2270)。
    /// 回数で諦めると、少しのあいだ遅いだけ (ほかの処理で CPU が重い) の llama-server まで止めて、5 分使えなくなるので時間で見る。
    /// </summary>
    internal static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(1);

    /// <param name="serverPath">llama-server の実行ファイル。</param>
    /// <param name="modelPath">zenz の GGUF ファイル。</param>
    /// <param name="serverRecords">起動した llama-server の記録を置くフォルダー (<see cref="ServerRecords"/>)。</param>
    /// <param name="timeoutMs">1 回の変換を待つ時間。</param>
    /// <param name="mozc">答えを確かめて文節に分ける Mozc (<see cref="DropUntypedReading"/>・<see cref="MozcConverter.BuildNow"/>)。止めるのは持ち主。</param>
    public ZenzaiConverter(string serverPath, string modelPath, string serverRecords, MozcConverter mozc, int timeoutMs = DefaultTimeoutMs, TimeProvider? time = null)
        : this(serverPath, modelPath, serverRecords, mozc, timeoutMs, time, Settle)
    {
    }

    private ZenzaiConverter(string serverPath, string modelPath, string serverRecords, MozcConverter mozc, int timeoutMs, TimeProvider? time, TimeSpan settle)
    {
        _serverRecords = serverRecords;
        _mozc = mozc;
        _time = time ?? TimeProvider.System;
        _serverPath = serverPath;
        _modelPath = modelPath;
        _timeoutMs = timeoutMs;
        _worker = new LatestRequestWorker<LiveRequest>(ProcessBackground, settle, _time);
    }

    /// <summary>
    /// llama-server に渡す引数。Apple シリコンでは同梱の llama-server に Metal に載せる層数を任せる。
    /// ポートは 0 にして llama-server に選ばせ、選んだポートは出力から読む (<see cref="ListeningEndpoint"/>)。Meltype が空きを調べてから渡すと、llama-server が待ち受けるまでにほかのプロセスがそのポートを取れる。
    /// Meltype は /completion しか使わないので、スロットの情報 (/slots) と Web UI は出さない。
    /// </summary>
    internal static List<string> ServerArguments(string modelPath, bool useMetal)
    {
        // -c (KV キャッシュのトークン数) は、文脈 (EngineContext.Passage の 100 文字。語彙に無い字は 1 文字 3 トークン) と読み (MaxReading の 80 文字)・
        // 特殊トークン・生成 (n_predict の 96) が入る 512 にする。いちばん長い要求 (語彙に無い字 100 文字の文脈と 80 文字の読み) は、b11719 で
        // プロンプト 389 トークンと生成 96 トークンの 485 トークンだった。KV キャッシュは 1 トークン 36 KB で、1024 より常駐メモリが約 18 MB 減る
        var arguments = new List<string> { "-m", modelPath, "--host", "127.0.0.1", "--port", "0", "--no-slots", "--no-webui", "-c", "512", "--parallel", "1",
            // zenz の前処理 (gpt2-small-japanese-char) は本家の llama.cpp に無く、読み込めない。gpt-2 に差し替えると本家でも動く (#849 で Serugu さんが確かめた)
            "--override-kv", "tokenizer.ggml.pre=str:gpt-2" };
        // Metal を使える Mac では空きメモリに応じた既定の割り当てを使う。ほかの環境では GPU を使わない。
        if (!useMetal) arguments.AddRange(["-ngl", "0"]);
        return arguments;
    }

    /// <summary>
    /// すでに動いている llama-server を使う (テストと自己診断の SelfCheck 用)。打鍵が続かない (1 件ずつ頼む) ので、要求をまとめずにすぐ頼む
    /// (まとめると、テストが偽の時計を settle だけ進めるまで裏の変換が始まらない)。
    /// </summary>
    internal ZenzaiConverter(Uri endpoint, MozcConverter mozc, int timeoutMs = DefaultTimeoutMs, TimeProvider? time = null) : this("", "", "", mozc, timeoutMs, time, TimeSpan.Zero)
    {
        _fixedEndpoint = endpoint;
        _endpoint = endpoint;
        _ready = true;
    }

    /// <summary>llama-server と GGUF ファイルが指定の場所にあるか (起動できるかは使ってみるまで分からない)。</summary>
    public bool IsInstalled => _fixedEndpoint is not null || File.Exists(_serverPath) && File.Exists(_modelPath);

    /// <summary>使えるか。何度も失敗したら諦める。</summary>
    public bool IsAvailable => IsInstalled && _failures < 3;

    /// <summary>何度も失敗して諦めたか (起動しない・答えない)。ファイルは見ない (ZenzaiHolder が変換のたびに見る)。</summary>
    public bool GaveUp => _failures >= 3;

    /// <summary>llama-server が起動して、変換を頼めるか (起動中は false)。</summary>
    public bool IsReady { get { lock (_gate) return _ready; } }

    /// <summary>応答が遅かったので、しばらく使わずに休んでいるか。</summary>
    public bool IsResting => Interlocked.Read(ref _pausedAt) is not 0 and var pausedAt && _time.GetElapsedTime(pausedAt) < Pause;

    /// <summary>一度でも答えたか (ZenzaiHolder が、使えていたあとの失敗を一時的なものと見るのに使う)。</summary>
    public bool HasAnswered => _hasAnswered;

    public event Action? ResultReady;

    /// <summary>サーバーの起動をバックグラウンドで始める (入力を始める前に呼ぶ)。</summary>
    public void WarmUp()
    {
        if (!IsAvailable) return;
        lock (_gate) EnsureStarting();
    }

    /// <summary>文脈は、文をまたぐ文章 (<see cref="EngineContext.Passage"/>)。無ければ「。」(文の始まり)。</summary>
    public IReadOnlyList<ConversionClause>? Convert(ConversionRequest request)
    {
        if (Live(request) is not { } live) return null;
        lock (_gate)
        {
            if (_cache.TryGetValue(live.Key, out var cached)) return cached;
            EnsureStarting();
            if (!_ready || _endpoint is null) return null;
        }
        _worker.Submit(live);
        if (!_worker.Wait(live, request.Deadline)) return null;
        lock (_gate) return _cache.TryGetValue(live.Key, out var answered) ? answered : null;
    }

    /// <summary>答えの控えを捨てる (DevTools の --zenzai-perf が、同じ読みを毎回 llama-server に頼んで測る)。</summary>
    internal void ClearCache()
    {
        lock (_gate)
        {
            _cache.Clear();
            _unbuilt.Clear();
        }
    }

    public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request)
    {
        if (Live(request) is not { } live) return null;
        lock (_gate) return _cache.TryGetValue(live.Key, out var cached) ? cached : null;
    }


    /// <summary>
    /// request に答えられるか (答えが控えにある・起動していて頼める)。読みが長すぎる・使えない・休んでいる・起動していない間と、
    /// 前に答えが無かった読みは false。
    /// </summary>
    public bool CanAnswer(ConversionRequest request)
    {
        if (Live(request) is not { } live) return false;
        lock (_gate) return _cache.TryGetValue(live.Key, out var cached) ? cached is not null : _ready;
    }

    /// <summary>request の控えのキー。変換しない読み・使えない・休んでいる間は null。</summary>
    private LiveRequest? Live(ConversionRequest request)
    {
        var (hiragana, before) = (request.Hiragana, request.Before);
        if (string.IsNullOrEmpty(hiragana) || hiragana.Length > MaxReading || !IsAvailable || IsResting) return null;
        var context = EngineContext.Passage(before) ?? NeutralContext;
        return new LiveRequest(hiragana, context, context + "\u0000" + hiragana);
    }

    private readonly record struct LiveRequest(string Hiragana, string Context, string Key);

    private void ProcessBackground(LiveRequest request)
    {
        try
        {
            // 答えが無くても知らせる。ライブ変換の表示 (ZenzaiUse.Require) は Zenzai の答えを待って Mozc の答えを見せていないので、
            // 時間切れで休む・続けて失敗して諦めると、Mozc の答えに替える。知らせないと、次の打鍵まで表示がかなのまま。
            // 知らせて再描画しても、休む間は頼まず、答えが無かった読みは頼み直さない (_cache) ので、同じ読みを頼み続けない。
            // Mozc が答えなかったときは知らせない。表示が変わる答えが無く、知らせると Mozc が休む間、再描画が同じ読みを頼み続ける
            if (ConvertNow(request.Hiragana, request.Context, request.Key)) ResultReady?.Invoke();
        }
        catch
        {
            // 失敗は ConvertNow の中で null にするので、ここに来るのはコードの誤り。使い続けると要求のたびに同じ例外になるので諦め
            // (ZenzaiHolder が止めて作り直す)、例外は背景の処理の一番外 (LatestRequestWorker) に投げてログに 1 回書く
            Fail();
            throw;
        }
    }

    // Mozc が答えなかったので答えを文節に分けられなかった (Mozc が戻るまで結果が決まらない) なら false
    private bool ConvertNow(string hiragana, string context, string key)
    {
        string? completed;
        lock (_gate) _unbuilt.Remove(key, out completed);
        var slow = false;
        if (completed is null)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(_timeoutMs), _time);
            completed = Complete(Prompt(hiragana, context), timeout.Token);
            // 経過時間を測って比べない。Windows の Environment.TickCount64 は約 16 ms 刻みなので、時間切れでも _timeoutMs より短く測れて、失敗に数えてしまう
            slow = timeout.IsCancellationRequested;
        }
        var answer = completed is null ? null : DropUntypedReading(_mozc, hiragana, completed);
        // 読みのままの答え (python + なら、になってしまう、先生に質問を + した) も、Mozc の候補 (かなのまま) で作れれば使う (#1975)。
        // Mozc の候補で作れない答えは使わない。llama-server は答えたので、失敗には数えない
        var built = answer is null ? null : _mozc.BuildNow(hiragana, answer);
        var clauses = (built as ClauseBuild.Built)?.Clauses;
        lock (_gate)
        {
            if (slow) Interlocked.Exchange(ref _pausedAt, _time.GetTimestamp());
            if (answer is null && slow)
            {
                if (_timingOutSince == 0) _timingOutSince = _time.GetTimestamp();
                else if (_time.GetElapsedTime(_timingOutSince) >= GiveUpAfter) _failures = 3;
            }
            else if (answer is null) _failures++;
            else { _failures = 0; _timingOutSince = 0; _hasAnswered = true; }
            if (_cache.Count >= MaxCache) _cache.Clear();
            if (_unbuilt.Count >= MaxCache) _unbuilt.Clear();
            // 遅いときは覚えない (休み明けにまた頼む)。答えが無かったことは覚える (_cache)
            if (built is ClauseBuild.Unanswered) _unbuilt[key] = completed!;
            else if (!slow) _cache[key] = clauses;
        }
        return built is not ClauseBuild.Unanswered;
    }

    /// <summary>
    /// Zenzai の答えが、まだ打っていない読みまで補っていれば (にゅうりょ → 入力、せっていをへんこ → 設定を変更)、最後の漢字の並びを打った読みのかなに戻す (issue #1511)。
    /// 漢字は読みの何文字にも当たるので、<see cref="IsPlausible"/> では分からない。
    /// Mozc の候補で作れる答えは、逆変換の読みが打った読みより長くても正しい (ぶんぴ → 分泌 の逆変換は ぶんぴつ)。
    /// Mozc が答えるまで待つので、ワーカーから呼ぶ。
    /// </summary>
    internal static string DropUntypedReading(MozcConverter mozc, string hiragana, string answer)
    {
        // かなが読みと合わない答えは、ここでは直さない (Mozc の候補で作れなければ使わない: MozcConverter.BuildNow)
        if (!IsPlausible(hiragana, answer) || mozc.IsBuiltFromCandidatesNow(hiragana, answer) != false || mozc.Reading(answer) is not { } reading
            || reading.Length <= hiragana.Length || !reading.StartsWith(hiragana, StringComparison.Ordinal)) return answer;
        var head = answer[..(answer.AsSpan().LastIndexOfAnyInRange('ぁ', 'ヿ') + 1)];
        return mozc.Reading(head) is { } typed && hiragana.StartsWith(typed, StringComparison.Ordinal) ? head + hiragana[typed.Length..] : hiragana;
    }

    /// <summary>zenz v3 系に渡す文は、文脈を先に置く。v2 の順序では前の文章が変換結果に混ざることがある。</summary>
    internal static string Prompt(string hiragana, string? context)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(context)) sb.Append(ContextMark).Append(ToHalfWidth(context));
        return sb.Append(InputMark).Append(ToKatakana(ToHalfWidth(hiragana))).Append(OutputMark).ToString();
    }

    /// <summary>
    /// 全角の英数字・記号 (！〜～) を半角にする。zenz は全角の ＊ ＃ ％ Ａ などを読めず、読みに無い字を出す (＊にほんご＊ → ô日本語瑤: issue #2231) が、半角なら読める。
    /// 読みの記号は全角になっている (ローマ字の * を ＊ にする) ので、zenz に渡す前に半角にする。答えの記号は、CompositionController が読みの記号に戻す。
    /// </summary>
    internal static string ToHalfWidth(string text) =>
        string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
                span[i] = source[i] is >= '！' and <= '～' ? (char)(source[i] - 0xFEE0) : source[i];
        });

    internal static string ToKatakana(string text) =>
        string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
                span[i] = source[i] is >= 'ぁ' and <= 'ゖ' ? (char)(source[i] + 0x60) : source[i];
        });

    private string? Complete(string prompt, CancellationToken timeout)
    {
        try
        {
            var body = new JsonObject
            {
                ["prompt"] = prompt,
                ["n_predict"] = 96,
                ["temperature"] = 0,
                ["top_k"] = 1,
                ["cache_prompt"] = true,
                ["parse_special"] = true,
            }.ToJsonString();
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_endpoint!, "completion"))
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
                Headers = { Authorization = _authorization },
            };
            using var response = _http.Send(request, timeout);
            if (!response.IsSuccessStatusCode) return null;
            using var reader = new StreamReader(response.Content.ReadAsStream(timeout), Encoding.UTF8);
            using var json = JsonDocument.Parse(reader.ReadToEnd());
            // 形の違う答え (content が無い・文字列でない) は、答えなかったのと同じ (失敗として数え、続けば諦める)
            var content = json.RootElement is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String
                ? c.GetString()
                : null;
            return Clean(content);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>
    /// 答えが読みと合っているか。答えのかな (カタカナはひらがなとして) と記号は、読みのその位置の文字と同じでないといけない。
    /// 漢字 1 文字と数字の並び 1 つは、読みの 1 文字以上に当たるとみなす (今日 → きょう)。英字の並び 1 つは、読みの同じ英字か、知っている英単語なら読みの 1 文字以上に当たる (Microsoft → まいくろそふと)。
    /// モデルが読みに無いものを続けた答え (はーどうぇ → ハードウェアウェア: issue #1675、きょうはで → 今日はでで・直前の文節の混入: issue #1511) は合わない。
    /// </summary>
    internal static bool IsPlausible(string hiragana, string answer)
    {
        var tokens = Tokens(answer);
        var reading = hiragana.Select(Normalize).ToArray();
        var dead = new HashSet<(int, int)>();
        return Match(0, 0);

        // tokens[t] 以降で reading[r] 以降をちょうど作れるか (作れなかった組は覚えて、もう試さない)
        bool Match(int t, int r)
        {
            if (t == tokens.Count) return r == reading.Length;
            if (r == reading.Length || dead.Contains((t, r))) return false;
            var (text, wildcard) = tokens[t];
            if (!wildcard ? Normalize(text[0]) == reading[r] && Match(t + 1, r + 1)
                : char.IsAsciiLetter(Normalize(text[0])) ? MatchLetters(t, r, text)
                : (text.Length == 1 && Normalize(text[0]) == reading[r] && Match(t + 1, r + 1)) || Enumerable.Range(r + 1, reading.Length - r).Any(end => Match(t + 1, end)))
                return true;
            dead.Add((t, r));
            return false;
        }

        // 英字の並びは、読みの同じ英字か、知っている英単語なら読みのかな 1 文字以上 (Microsoft → まいくろそふと) に当たる。
        // 知らない綴りをかなに当てると、モデルが読みのかなを英字に書き換えた答え (ざい → Zei、なー → ner、かじゅある → cageal: issue #2563) も合ってしまう
        bool MatchLetters(int t, int r, string text)
        {
            if (r + text.Length <= reading.Length && text.Select(Normalize).SequenceEqual(reading[r..(r + text.Length)]) && Match(t + 1, r + text.Length)) return true;
            if (!KnownEnglish.Value.Contains(text.ToLowerInvariant()) && !DictionarySource.EnglishWords.Contains(text.ToLowerInvariant())) return false;
            for (var end = r + 1; end <= reading.Length && !char.IsAsciiLetterOrDigit(reading[end - 1]); end++)
                if (Match(t + 1, end)) return true;
            return false;
        }
    }

    // 英字の答えをかなの読みに当ててよい語: よく使う英単語 (english.txt) と英語の固有名詞 (propernouns.txt)。english-words.txt は MatchLetters で引く
    private static readonly Lazy<FrozenSet<string>> KnownEnglish = new(() => [.. DictionarySource.Load("english.txt", null), .. DictionarySource.Load("propernouns.txt", null)]);

    private static bool IsSymbol(char c) => char.IsPunctuation(c) || char.IsSymbol(c) || char.IsWhiteSpace(c);

    /// <summary>答えを、読みと 1 文字ずつ比べる文字 (かな・記号) と、読みの 1 文字以上に当たる字 (漢字 1 文字・英数字の並び) に分ける。</summary>
    private static List<(string Text, bool Wildcard)> Tokens(string answer)
    {
        var tokens = new List<(string, bool)>();
        for (var i = 0; i < answer.Length;)
        {
            var c = Normalize(answer[i]);
            if (char.IsAsciiLetterOrDigit(c))
            {
                var end = i;
                while (end < answer.Length && char.IsAsciiLetterOrDigit(Normalize(answer[end]))) end++;
                tokens.Add((answer[i..end], true));
                i = end;
                continue;
            }
            var length = char.IsSurrogatePair(answer, i) ? 2 : 1;
            var kana = c is >= 'ぁ' and <= 'ゖ' or 'ー' or 'ゝ' or 'ゞ';
            tokens.Add((answer.Substring(i, length), !kana && !char.IsAsciiLetterOrDigit(c) && !IsSymbol(c)));
            i += length;
        }
        return tokens;
    }

    /// <summary>比べるための文字: カタカナはひらがな (ヵ・ヶ は漢字と同じ扱いのまま)、全角の英数字・記号は半角。</summary>
    private static char Normalize(char c) => c switch
    {
        >= 'ァ' and <= 'ヴ' and not ('ヵ' or 'ヶ') => (char)(c - 0x60),
        >= '！' and <= '～' => (char)(c - 0xFEE0),
        _ => c,
    };

    /// <summary>
    /// 生成された文字列から、終わりの記号 (EOS や U+EE0x) 以降と前後の空白を取り除く。
    /// 空のとき、または入力欄に確定できない文字 (制御文字・書式文字・私用領域・未割り当て・行/段落区切り・置換文字) を含むときは null。
    /// </summary>
    internal static string? Clean(string? content)
    {
        if (content is null) return null;
        var end = content.AsSpan().IndexOfAny(OutputBoundaries);
        if (end >= 0) content = content[..end];
        content = content.Replace("</s>", "").Replace("<s>", "").Trim();
        if (content.Length == 0) return null;
        foreach (var rune in content.EnumerateRunes())
        {
            if (rune == Rune.ReplacementChar || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
                or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                return null;
        }
        return content;
    }

    private void EnsureStarting()
    {
        if (_ready || _starting is not null || _disposed) return;
        _starting = Task.Run(Start);
    }

    private void Start()
    {
        try
        {
            var info = new ProcessStartInfo(_serverPath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var argument in ServerArguments(_modelPath, OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64))
                info.ArgumentList.Add(argument);
            // API キーは llama-server の起動時だけ作る。Android の NativeAOT では乱数生成に APK 未同梱の OpenSSL が必要。
            // ほかのプロセスから変換を頼めないようにし、ほかのユーザーからも読める引数にはキーを入れない。
            var apiKey = System.Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            info.Environment["LLAMA_API_KEY"] = apiKey;
            // Windows 版の llama.cpp は既定で全物理コアを使い、計算後も 200ms ほど CPU を使用し続ける。ライブ変換では打鍵のたびに変換するため、入力中はこの状態が続く。
            // そこでスレッド数を 4 までに制限し (zenz は小さいモデルなので、4 より増やしてもほとんど速くならない)、計算後に CPU を使い続ける時間を短くする。どの設定を読むかはビルドにより異なる:
            // LLVM / Intel の OpenMP でビルドしたもの (本家の Windows の CPU 版) は KMP_BLOCKTIME を読むので、5ms にする。
            // OpenMP なしのビルドは --poll を読むので、0 にする (--poll は、次の計算が来たかを CPU を使ってループで確かめ続ける長さ。0 にするとループせず、すぐに条件変数で待つ)。
            // MSVC の OpenMP でビルドしたものはどちらも読まず、スレッド数の制限だけになる (OMP_WAIT_POLICY=PASSIVE なら CPU 時間は減るが、変換が 20ms ほど遅くなる)
            // LLAMA_ARG_THREADS・KMP_BLOCKTIME が設定されている場合は、その値を優先する (-t は LLAMA_ARG_THREADS より優先されるため付けない)
            if (!info.Environment.ContainsKey("LLAMA_ARG_THREADS"))
            {
                info.ArgumentList.Add("-t");
                info.ArgumentList.Add(Math.Min(Environment.ProcessorCount, 4).ToString(CultureInfo.InvariantCulture));
            }
            info.ArgumentList.Add("--poll");
            info.ArgumentList.Add("0");
            info.Environment.TryAdd("KMP_BLOCKTIME", "5");
            EndStaleServers(_serverRecords);
            var process = Process.Start(info);
            if (process is null) { Fail(); return; }
            // Meltype が強制終了されても、llama-server が残らないようにする (Windows: ジョブに入れる。入れておくと、親が消えたとき OS が一緒に終わらせる)
            BindToThisProcess(process);
            using (var self = Process.GetCurrentProcess())
            {
                _pidFile = RecordServer(_serverRecords, process.Id, Path.GetFileNameWithoutExtension(_serverPath), StartStamp(process), self.Id, StartStamp(self));
            }
            // 出力は待ち受けたアドレスの行だけを見て、ほかは読み捨てる (読まないとパイプが詰まってサーバーが止まる)
            var listening = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            DataReceivedEventHandler read = (_, e) => { if (ListeningEndpoint(e.Data) is { } address) listening.TrySetResult(address); };
            process.OutputDataReceived += read;
            process.ErrorDataReceived += read;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            lock (_gate)
            {
                if (_disposed)
                {
                    Kill(process);
                    DeletePidFile();
                    return;
                }
                _process = process;
            }
            // llama-server は、モデルを読み込んで変換を受けられるようになってから待ち受けたアドレスを書く
            var deadline = Environment.TickCount64 + StartTimeoutMs;
            while (Environment.TickCount64 < deadline && !process.HasExited && !_disposed)
            {
                if (listening.Task.Wait(200))
                {
                    lock (_gate)
                    {
                        _endpoint = listening.Task.Result;
                        _authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                        _ready = true;
                    }
                    ResultReady?.Invoke();
                    return;
                }
            }
            Fail();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or ObjectDisposedException or CryptographicException)
        {
            Fail();
        }
    }

    /// <summary>llama-server の出力の 1 行が待ち受けたアドレスの行 (… listening on http://127.0.0.1:54986) なら、そのアドレス。</summary>
    internal static Uri? ListeningEndpoint(string? line) =>
        line is not null && ListeningLine().Match(line) is { Success: true } match ? new Uri($"http://127.0.0.1:{match.Groups[1].Value}/") : null;

    [GeneratedRegex(@"listening on http://127\.0\.0\.1:([1-9][0-9]*)")]
    private static partial Regex ListeningLine();

    private void Fail()
    {
        lock (_gate) { _failures = 3; }
    }

    // ---- llama-server を残さない ----

    // 起動した llama-server 1 つにつき 1 ファイル。同じ PC で Meltype が複数動く (IME と自己診断など) ので、持ち主の Meltype も書く。
    // 置き場所はユーザーのデータフォルダー。一時フォルダーは Linux ではすべてのユーザーが書ける /tmp なので、ほかのユーザーが置いた記録を読まないように使わない。
    // 前の版が一時フォルダー (meltype-zenzai) に書いた記録は読まない
    internal static string ServerRecords(string dataDirectory) => Path.Combine(dataDirectory, "zenzai-servers");

    private readonly string _serverRecords;
    private string? _pidFile;

    /// <summary>起動した llama-server と、持ち主の Meltype を directory に書いておく (<see cref="EndStaleServers"/> が読む)。書いたファイルを返す。</summary>
    internal static string? RecordServer(string directory, int pid, string name, long startTicks, int ownerPid, long ownerStartTicks)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var file = Path.Combine(directory, $"{pid}.pid");
            File.WriteAllText(file, $"{pid}\n{name}\n{startTicks}\n{ownerPid}\n{ownerStartTicks}\n{StampUnit}");
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// 持ち主の Meltype が終わったのに残っている llama-server (強制終了されたときなど) を終わらせる。持ち主が動いているものは止めない。
    /// PID は使い回されるので、プロセスは名前と起動した時刻も同じときだけ同じものとみなす (ユーザーが自分で動かしている別の llama-server を止めないように)。
    /// </summary>
    public static void EndStaleServers(string directory)
    {
        string[] files;
        try { files = Directory.Exists(directory) ? Directory.GetFiles(directory, "*.pid") : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        foreach (var file in files)
        {
            try
            {
                var lines = File.ReadAllLines(file);
                if (lines.Length < 5 || !int.TryParse(lines[0], out var pid) || !long.TryParse(lines[2], out var startTicks) ||
                    !int.TryParse(lines[3], out var ownerPid) || !long.TryParse(lines[4], out var ownerStartTicks))
                {
                    File.Delete(file);
                    continue;
                }
                // 6 行目が無いのは、起動した時刻を StartTime で書いていた版の記録
                var unit = lines.Length > 5 ? lines[5] : UtcTicksUnit;
                if (unit != StampUnit && unit != UtcTicksUnit)
                {
                    File.Delete(file);
                    continue;
                }
                if (IsRunning(ownerPid, null, ownerStartTicks, unit)) continue;
                File.Delete(file);
                // Linux で StartTime を書いていた版の記録は、サーバーが同じプロセスか確かめられないので終わらせない (記録だけ消す)
                if (unit != StampUnit || !IsRunning(pid, lines[1], startTicks, unit)) continue;
                using var stale = Process.GetProcessById(pid);
                Kill(stale);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private void DeletePidFile()
    {
        try { if (_pidFile is not null) File.Delete(_pidFile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>pid のプロセスが動いていて、単位 unit で記録した起動した時刻 (name があれば名前も) が同じか。</summary>
    private static bool IsRunning(int pid, string? name, long start, string unit)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (name is not null && !string.Equals(process.ProcessName, name, StringComparison.OrdinalIgnoreCase)) return false;
            if (unit == StampUnit) return StartStamp(process) == start;
            // Linux で StartTime を書いていた版の記録。書いたプロセスと読むプロセスで数 µs ずれるので、1 秒未満の差を同じとみなす。
            // 持ち主が動いているかを、動いている側に倒して決めるのにだけ使う (終わらせるサーバーの照合には使わない)
            return Math.Abs(process.StartTime.ToUniversalTime().Ticks - start) < TimeSpan.TicksPerSecond;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { return false; }
    }

    // 記録の 6 行目に書く、起動した時刻の単位
    private const string UtcTicksUnit = "utc-ticks", ProcStartTimeUnit = "proc-starttime";

    private static string StampUnit => OperatingSystem.IsLinux() ? ProcStartTimeUnit : UtcTicksUnit;

    /// <summary>
    /// プロセスの起動した時刻。どのプロセスから読んでも同じ値になる。
    /// Linux は /proc/[pid]/stat の starttime (OS の起動からのクロック数)。Linux の .NET の StartTime は、これに読むプロセスごとに時計から見積もった OS の起動時刻を足すので、別のプロセスが読むと数 µs ずれる。
    /// </summary>
    internal static long StartStamp(Process process)
    {
        if (!OperatingSystem.IsLinux()) return process.StartTime.ToUniversalTime().Ticks;
        var stat = File.ReadAllText($"/proc/{process.Id}/stat");
        // 2 つ目の項目 (comm) は括弧で囲まれ、空白や括弧を含むことがある。starttime は 22 番目の項目
        var fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
        return long.Parse(fields[22 - 3], CultureInfo.InvariantCulture);
    }

    /// <summary>Windows: Meltype が終わる (強制終了も含む) と、llama-server も OS が終わらせる (<see cref="WindowsProcessJob"/>)。</summary>
    private static void BindToThisProcess(Process process)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            WindowsProcessJob.Bind(process.Handle);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // もう終わっていた
        }
    }

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public void Dispose()
    {
        _worker.Dispose();
        Process? process;
        lock (_gate)
        {
            _disposed = true;
            process = _process;
            _process = null;
            _ready = false;
        }
        if (process is not null)
        {
            Kill(process);
            process.Dispose();
        }
        DeletePidFile();
        _http.Dispose();
    }
}
