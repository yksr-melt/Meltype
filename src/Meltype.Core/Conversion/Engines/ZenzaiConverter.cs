// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Buffers;
using System.Globalization;
using System.Text;
using Meltype.Libraries.Lexicon;

namespace Meltype.Conversion.Engines;

/// <summary>
/// Zenzai (azooKey のニューラルかな漢字変換モデル zenz) で変換する。モデルは変換ヘルパー (native/zenzai/meltype_zenzai_helper.cpp) を別のプロセスで動かして使う。
///
/// 読み (ひらがな) をカタカナにして、zenz v3 系の入力の形 (U+EE02 文脈 U+EE00 読み U+EE01) でヘルパーに頼み、
/// 貪欲に生成した文字列を変換結果にする。ヘルパーが無い・起動できない・応答しないときは null を返すので、呼び出し側で別の変換エンジンを使う。
/// 起動はバックグラウンドで行い、準備できるまでの変換は待たずに null を返す。
/// 結果は文節に区切らず、読み全体 1 つの文節で返す。
/// 答えに近いはずの下書き (<see cref="Draft"/>) も渡す。ヘルパーは下書きを 1 回の batch で検証するので、当たるほど速く答える。
/// </summary>
internal sealed class ZenzaiConverter : IKanjiConverter, IDisposable
{
    private const char InputMark = '\uEE00';
    private const char OutputMark = '\uEE01';
    private const char ContextMark = '\uEE02';
    private const char Separator = '\x1f';
    private static readonly SearchValues<char> OutputBoundaries = SearchValues.Create("\uEE00\uEE01\uEE02\uEE03\uEE04\uEE05\uEE06\uEE07\uEE08\n");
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

    private readonly ILineHelper _helper;
    private readonly string _modelPath;
    private readonly object _gate = new();
    // 読み (文脈つき) → 答え。null は答えが無かった読み (失敗した)。控えに無い読みは、まだ答えていない (頼んでいる途中か、まだ頼んでいない)。
    // 答えが無かった読みは頼み直さない。頼み直すと、答えを待つライブ変換の表示 (ZenzaiUse.Require) に知らせるたびに再描画が同じ読みを頼み、
    // 同じ失敗 (温度 0 なので、捨てる答え (Clean) は毎回同じ) が続いて諦めてしまう。一時的な失敗でも、その読みは Mozc の答えを使う
    private readonly Dictionary<string, string?> _cache = new(StringComparer.Ordinal);
    private Task? _starting;
    private bool _ready;
    private volatile bool _disposed;
    private volatile int _failures;
    private volatile bool _hasAnswered;
    private readonly LatestRequestWorker<LiveRequest> _worker;
    private readonly MozcConverter? _mozc;

    // 打鍵が続く間は最後の読みだけを推論する (CPU のみのときに推論が積み重ならないように)
    private const int CpuSettleMs = 60, GpuSettleMs = 10;

    private readonly TimeProvider _time;
    // 応答が遅かった (CPU の負荷が高いなど) ときは、しばらく使わず Mozc に任せる。
    internal static readonly TimeSpan Pause = TimeSpan.FromSeconds(5);
    // 休み始めた時刻 (_time.GetTimestamp。休んだことが無ければ 0)
    private long _pausedAt;
    // 続けて間に合わなくなった最初の時刻 (_time.GetTimestamp。間に合えば 0)。_gate の中で読み書きする
    private long _timingOutSince;

    /// <summary>
    /// 間に合わないのがこの時間続いたら諦める (受け取ったまま答えなくなったヘルパーを作り直す: issue #2270)。
    /// 回数で諦めると、少しのあいだ遅いだけ (ほかの処理で CPU が重い) のヘルパーまで止めて、5 分使えなくなるので時間で見る。
    /// </summary>
    internal static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(1);

    /// <param name="helperPath">meltype_zenzai_helper の実行ファイル。</param>
    /// <param name="modelPath">zenz の GGUF ファイル。</param>
    /// <param name="timeoutMs">1 回の変換を待つ時間。</param>
    /// <param name="device">使う GPU。空なら CPU だけで計算する。</param>
    /// <param name="gpuDirectory">GPU 版の llama.cpp のフォルダー (GPU で計算する部分をここから読む)。空なら同梱のものだけ。</param>
    /// <param name="mozc">下書きを作り、答えを確かめる Mozc (<see cref="Draft"/>・<see cref="DropUntypedReading"/>)。null なら使わない。止めるのは持ち主。</param>
    public ZenzaiConverter(string helperPath, string modelPath, int timeoutMs = DefaultTimeoutMs, string device = "", string gpuDirectory = "", MozcConverter? mozc = null, TimeProvider? time = null)
        : this(new HelperProcess("Zenzai", helperPath, HelperArguments(modelPath, device, gpuDirectory, Math.Min(Environment.ProcessorCount, 4)), timeoutMs, HelperEnvironment),
            modelPath, device.Trim().Length == 0 ? CpuSettleMs : GpuSettleMs, mozc, time, ready: false)
    {
    }

    /// <summary>動いているヘルパーに変換を頼む (テスト用)。</summary>
    internal ZenzaiConverter(ILineHelper helper, MozcConverter? mozc = null, TimeProvider? time = null) : this(helper, "", CpuSettleMs, mozc, time, ready: true)
    {
    }

    /// <param name="modelPath">ファイルがあるかを見るだけ (空なら見ない)。</param>
    /// <param name="ready">helper が動いているか。false なら、最初の変換で起動する。</param>
    private ZenzaiConverter(ILineHelper helper, string modelPath, int settleMs, MozcConverter? mozc, TimeProvider? time, bool ready)
    {
        _helper = helper;
        _modelPath = modelPath;
        _mozc = mozc;
        _time = time ?? TimeProvider.System;
        _ready = ready;
        _worker = new LatestRequestWorker<LiveRequest>(ProcessBackground, settleMs);
    }

    /// <summary>
    /// ヘルパーに渡す引数 (issue #1307: 使う GPU)。使う GPU が空なら CPU だけで計算する。
    /// スレッドは 4 までにする (zenz は小さいモデルなので、4 より増やしてもほとんど速くならない。増やすと、ライブ変換で打鍵のたびに多くのコアを使う)。
    /// </summary>
    internal static List<string> HelperArguments(string modelPath, string device, string gpuDirectory, int threads)
    {
        var arguments = new List<string> { modelPath, "--threads", threads.ToString(CultureInfo.InvariantCulture) };
        if (device.Trim() is { Length: > 0 } name) arguments.AddRange(["--device", name]);
        if (gpuDirectory.Trim() is { Length: > 0 } directory) arguments.AddRange(["--backends", directory]);
        return arguments;
    }

    // 本家の Windows の CPU 版の llama.cpp は LLVM の OpenMP でビルドしてあり、計算後も 200ms ほど CPU を使い続ける。ライブ変換では打鍵のたびに変換するため、入力中はこの状態が続く。
    // OpenMP は KMP_BLOCKTIME を読むので 5ms にする (OpenMP なしのビルドは、ヘルパーがスレッドプールの poll を 0 にする)。設定されていればその値を使う
    private static readonly Dictionary<string, string> HelperEnvironment = new() { ["KMP_BLOCKTIME"] = "5" };

    /// <summary>ヘルパーと GGUF ファイルが指定の場所にあるか (起動できるかは使ってみるまで分からない)。</summary>
    public bool IsInstalled => _helper.IsInstalled && (_modelPath.Length == 0 || File.Exists(_modelPath));

    /// <summary>使えるか。何度も失敗したら諦める。</summary>
    public bool IsAvailable => IsInstalled && _failures < 3;

    /// <summary>何度も失敗して諦めたか (起動しない・答えない)。ファイルは見ない (ZenzaiHolder が変換のたびに見る)。</summary>
    public bool GaveUp => _failures >= 3;

    /// <summary>ヘルパーが起動して、変換を頼めるか (起動中は false)。</summary>
    public bool IsReady { get { lock (_gate) return _ready; } }

    /// <summary>応答が遅かったので、しばらく使わずに休んでいるか。</summary>
    public bool IsResting => Interlocked.Read(ref _pausedAt) is not 0 and var pausedAt && _time.GetElapsedTime(pausedAt) < Pause;

    /// <summary>一度でも答えたか (ZenzaiHolder が、使えていたあとの失敗を一時的なものと見るのに使う)。</summary>
    public bool HasAnswered => _hasAnswered;

    public event Action? ResultReady;

    /// <summary>ヘルパーの起動をバックグラウンドで始める (入力を始める前に呼ぶ)。</summary>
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
            if (_cache.TryGetValue(live.Key, out var cached)) return Answer(live, cached);
            EnsureStarting();
            if (!_ready) return null;
        }
        _worker.Submit(live);
        if (!_worker.Wait(live, ConversionRequest.RemainingMs(request.Deadline))) return null;
        lock (_gate) return _cache.TryGetValue(live.Key, out var answered) ? Answer(live, answered) : null;
    }

    /// <summary>答えの控えを捨てる (DevTools の --zenzai-perf が、同じ読みを毎回ヘルパーに頼んで測る)。</summary>
    internal void ClearCache()
    {
        lock (_gate) _cache.Clear();
    }

    public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request)
    {
        if (Live(request) is not { } live) return null;
        lock (_gate) return _cache.TryGetValue(live.Key, out var cached) ? Answer(live, cached) : null;
    }

    private static List<ConversionClause>? Answer(LiveRequest live, string? answer) => answer is null ? null : [new ConversionClause(live.Hiragana, answer)];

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
        return new LiveRequest(hiragana, context, Key(context, hiragana));
    }

    private static string Key(string context, string hiragana) => context + "\u0000" + hiragana;

    private readonly record struct LiveRequest(string Hiragana, string Context, string Key);

    private void ProcessBackground(LiveRequest request)
    {
        try
        {
            // 答えが無くても知らせる。ライブ変換の表示 (ZenzaiUse.Require) は Zenzai の答えを待って Mozc の答えを見せていないので、
            // 時間切れで休む・続けて失敗して諦めると、Mozc の答えに替える。知らせないと、次の打鍵まで表示がかなのまま。
            // 知らせて再描画しても、休む間は頼まず、答えが無かった読みは頼み直さない (_cache) ので、同じ読みを頼み続けない。
            // 壊れた答えも知らせる (使うかは HybridConverter が Mozc の候補と比べて決めるので、ここでは分からない。使わなければ表示は変わらない)
            ConvertNow(request.Hiragana, request.Context, request.Key);
            ResultReady?.Invoke();
        }
        catch
        {
            // 失敗は ConvertNow の中で null にするので、ここに来るのはコードの誤り。使い続けると要求のたびに同じ例外になるので諦め
            // (ZenzaiHolder が止めて作り直す)、例外は背景の処理の一番外 (LatestRequestWorker) に投げてログに 1 回書く
            Fail();
            throw;
        }
    }

    private IReadOnlyList<ConversionClause>? ConvertNow(string hiragana, string context, string key)
    {
        // 読みのままの答え (python + なら、になってしまう、先生に質問を + した) も使う (#1975)。
        // 壊れた答え (はーどうぇ → ハードウェアウェア…) かは、Mozc の候補と比べられる HybridConverter が決める
        // 止めたあとに頼むと、ヘルパーを起動し直してしまう (止める人がいない)
        if (_disposed) return null;
        var reply = _helper.Send(Prompt(hiragana, context) + Separator + Draft(hiragana, context));
        // 答えなかったヘルパーが動いていれば、時間内に答えられなかった (遅い)。遅れて来る答えを次の要求の答えと取り違えないように止め、次の要求で起動し直す
        var slow = reply is null && _helper.IsRunning;
        if (reply is null) _helper.Reset();
        var answer = Clean(reply);
        if (answer is not null && _mozc is not null) answer = DropUntypedReading(_mozc, hiragana, answer);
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
            // 遅いときは覚えない (休む間は頼まないので、休み明けにまた頼む)。答えが無かったことは覚える (_cache)
            if (!slow) _cache[key] = answer;
        }
        return answer is null ? null : [new ConversionClause(hiragana, answer)];
    }

    /// <summary>
    /// ヘルパーに渡す下書き。同じ文脈で前に答えた読みのうち、今の読みの先頭と同じでいちばん長いものの答え (ライブ変換で 1 文字ずつ打つと、前の打鍵の答えがほぼそのまま続く)。
    /// 無ければ Mozc の変換結果。どちらも無ければ空 (ヘルパーは 1 トークンずつ生成する)。下書きは速さだけに効き、答えは変わらない。
    /// Mozc が答えるまで待つので、ワーカーから呼ぶ。
    /// </summary>
    private string Draft(string hiragana, string context)
    {
        string? previous = null;
        lock (_gate)
        {
            for (var length = hiragana.Length - 1; length > 0 && previous is null; length--)
                if (_cache.TryGetValue(Key(context, hiragana[..length]), out var answer)) previous = answer;
        }
        var draft = previous ?? (_mozc?.ConvertWithCandidatesNow(hiragana) is { } clauses ? string.Concat(clauses.Select(c => c.Clause.Text)) : "");
        return draft.Contains(Separator, StringComparison.Ordinal) ? "" : draft;
    }

    /// <summary>
    /// Zenzai の答えが、まだ打っていない読みまで補っていれば (にゅうりょ → 入力、せっていをへんこ → 設定を変更)、最後の漢字の並びを打った読みのかなに戻す (issue #1511)。
    /// 漢字は読みの何文字にも当たるので、<see cref="IsPlausible"/> では分からない。
    /// Mozc の候補で作れる答えは、逆変換の読みが打った読みより長くても正しい (ぶんぴ → 分泌 の逆変換は ぶんぴつ)。
    /// Mozc が答えるまで待つので、ワーカーから呼ぶ。
    /// </summary>
    internal static string DropUntypedReading(MozcConverter mozc, string hiragana, string answer)
    {
        // かなが読みと合わない答えは、HybridConverter が使わずに Mozc に任せる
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
    private static readonly Lazy<HashSet<string>> KnownEnglish = new(() => [.. DictionarySource.Load("english.txt", null), .. DictionarySource.Load("propernouns.txt", null)]);

    /// <summary>
    /// 答えの記号が、読みの記号 (打った 、。「」？ など) とすべて同じか。<see cref="IsPlausible"/> は漢字・英数字を読みの何文字にも当てるので、
    /// 記号が消えた答え (りんごを、たべた → 林檎を食べた) も通す。
    /// </summary>
    internal static bool KeepsSymbols(string hiragana, string answer) =>
        hiragana.Select(Normalize).Where(IsSymbol).SequenceEqual(answer.Select(Normalize).Where(IsSymbol));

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
        if (!_helper.Start())
        {
            Fail();
            return;
        }
        lock (_gate)
        {
            if (!_disposed) _ready = true;
        }
        // 起動している間に止めた (Dispose) なら、起動したヘルパーを止める
        if (_disposed) _helper.Dispose();
        else ResultReady?.Invoke();
    }

    private void Fail()
    {
        lock (_gate) { _failures = 3; }
    }

    public void Dispose()
    {
        _worker.Dispose();
        lock (_gate)
        {
            _disposed = true;
            _ready = false;
        }
        _helper.Dispose();
    }
}
