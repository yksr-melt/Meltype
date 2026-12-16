// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using Meltype.Libraries.Chars;

namespace Meltype.Conversion.Engines;

/// <summary>
/// Mozc (Google 日本語入力のオープンソース版、BSD-3-Clause) の変換エンジン。<see cref="IMozcEngine"/> に 1 つずつ変換を頼む。
/// Mozc が無い・起動できない・応答しないときは null を返す (呼び出し側はかなのまま見せる)。
/// </summary>
internal sealed class MozcConverter : IKanjiConverter, IDisposable
{
    private readonly IMozcEngine _engine;
    // Mozc とのやり取りの順番を守る。応答を待つ間も持つので、入力スレッドでは取らない
    private readonly object _gate = new();
    // 変換の結果の控えと、その回数を守る。Mozc の応答を待つ間は持たない (_gate の中で取ってよい。逆は取らない)
    private readonly object _resultsGate = new();
    private readonly Dictionary<string, List<(string Reading, IReadOnlyList<string> Candidates, bool UserWord)>?> _conversions = new(StringComparer.Ordinal);
    // 控えを捨てた回数 (_resultsGate の中で読み書きする)。待っている間に捨てられた答えを、頼み直すために見る
    private long _cacheClears;
    private readonly LatestRequestWorker<(string, string)> _worker;
    private volatile int _failures;
    private readonly TimeProvider _time;
    // 諦めた時刻 (_time.GetTimestamp)
    private long _gaveUpAt;
    // 一時的に答えない (重い・ウイルス対策ソフトが調べている) だけで、再起動までかなのままにしない (issue #2269)。
    // 変換は Mozc が頼りなので、Zenzai (ZenzaiHolder.RetryAfter の 5 分) より早く試し直す。試して失敗したら、また同じだけ待つ
    internal static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);
    // 送りたいユーザー辞書の語と、それを受け取った Mozc の起動の回数 (受け取っていなければ -1)。_gate の中で読み書きする
    private IReadOnlyList<(string Reading, string Word, string Pos)>? _dictionary;
    private int _dictionaryLaunch = -1;

    // 性能の計測用の回数と時間 (--perf)。ロックの中で数えるだけなので、ふだんの入力は遅くならない
    private long _requests;
    private long _cacheHits;
    private long _helperCalls;
    private long _helperTicks;

    // 終了した。終了のあとで裏の処理 (変換・WarmUp) が動いても、Mozc を起動し直さない
    private volatile bool _disposed;

    /// <param name="engine">Mozc。この MozcConverter が Dispose する。</param>
    public MozcConverter(IMozcEngine engine, TimeProvider? time = null)
    {
        _engine = engine;
        _time = time ?? TimeProvider.System;
        _worker = new LatestRequestWorker<(string, string)>(ProcessBackground, TimeSpan.Zero, _time);
    }

    public event Action? ResultReady;

    /// <summary>Mozc があるか (起動できるかは使ってみるまで分からない)。</summary>
    public bool IsInstalled => _engine.IsInstalled;

    /// <summary>使えるか。何度も失敗したら、しばらく諦める。</summary>
    public bool IsAvailable => IsInstalled && (_failures < 3 || _time.GetElapsedTime(Interlocked.Read(ref _gaveUpAt)) >= RetryAfter);

    public IReadOnlyList<ConversionClause>? Convert(ConversionRequest request) => ConvertWithCandidates(request)?.Select(s => s.Clause with { Candidates = s.Candidates }).ToList();

    public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request) => CachedWithCandidates(request)?.Select(s => s.Clause with { Candidates = s.Candidates }).ToList();

    /// <summary>
    /// Convert と同じ文節と、この変換で受け取った文節ごとの候補。
    /// 前の文脈 (request.Before) は Mozc に渡さない (Mozc の文脈はいつも空)。Mozc は前の文字列のうち最後の英数字の語しか文脈にせず、
    /// それも後ろのかなを付属語にしない (python + なら → 奈良) ので、英数字の語は読みに入れて頼む (Conversion の EngineClauses.EngineRequest)。
    /// </summary>
    internal IReadOnlyList<(ConversionClause Clause, IReadOnlyList<string> Candidates)>? ConvertWithCandidates(ConversionRequest request) =>
        WithCandidates(Query("", request.Hiragana, request.Deadline));

    /// <summary>ConvertWithCandidates と同じ文節と候補のうち、控えにあるもの (<see cref="IKanjiConverter.Cached"/>)。</summary>
    internal IReadOnlyList<(ConversionClause Clause, IReadOnlyList<string> Candidates)>? CachedWithCandidates(ConversionRequest request) =>
        WithCandidates(Peek("", request.Hiragana));

    /// <summary>ConvertWithCandidates と同じ。Mozc が答えるまで待つので、入力スレッドでは呼ばない。</summary>
    internal IReadOnlyList<(ConversionClause Clause, IReadOnlyList<string> Candidates)>? ConvertWithCandidatesNow(string hiragana) =>
        WithCandidates(Request("", hiragana));

    /// <summary>answer を、文節ごとの候補を 1 つずつ選んでつなげて作れるか (<see cref="BuildNow"/>。区切りを変えて作れるものも含む)。答えなかったら null。Mozc が答えるまで待つので、入力スレッドでは呼ばない。</summary>
    internal bool? IsBuiltFromCandidatesNow(string hiragana, string answer) => BuildNow(hiragana, answer) switch
    {
        ClauseBuild.Built => true,
        ClauseBuild.Unbuildable => false,
        ClauseBuild.Unanswered => null,
        _ => throw new UnreachableException(),
    };

    /// <summary>
    /// text を、文節ごとに候補を 1 つずつ選んでつなげて作れるなら、文節の区切りはそのままで、選んだ候補を文字列にした文節の並び。
    /// 作れなければ null。候補は順位の高い方から試す (同じ text を作れる選び方が複数あるとき、変換エンジンの順位に近い方)。
    /// 変換エンジンは読みの中の半角の英数字を全角にする (15にち → １５日) ので、文節の読みに半角の英数字があれば、
    /// 候補と text のその部分を半角にそろえてから比べる (TextChars.NormalizeHalfWidth と同じ。返す文字列も半角)。
    /// </summary>
    internal static IReadOnlyList<ConversionClause>? Align(IReadOnlyList<(ConversionClause Clause, IReadOnlyList<string> Candidates)> clauses, string text)
    {
        var lists = clauses.Select(Choices).ToList();
        var chosen = new string[clauses.Count];
        var dead = new HashSet<(int Clause, int Position)>();
        return Fill(0, 0) ? clauses.Select((c, i) => new ConversionClause(c.Clause.Reading, chosen[i]) { Candidates = c.Candidates }).ToList() : null;

        // clause 番目から後ろの文節で、text の position 文字目から後ろを作れるか (作れなかった組は覚えて、もう試さない)
        bool Fill(int clause, int position)
        {
            if (clause == clauses.Count) return position == text.Length;
            if (dead.Contains((clause, position))) return false;
            foreach (var candidate in lists[clause])
            {
                if (!Matches(text, position, candidate, clauses[clause].Clause.Reading)) continue;
                if (!Fill(clause + 1, position + candidate.Length)) continue;
                chosen[clause] = candidate;
                return true;
            }
            dead.Add((clause, position));
            return false;
        }
    }

    /// <summary>文節で選べる文字列 (<see cref="Align"/> が text と比べる形)。</summary>
    private static List<string> Choices((ConversionClause Clause, IReadOnlyList<string> Candidates) c) =>
        (c.Candidates.Contains(c.Clause.Text) ? c.Candidates : [c.Clause.Text, .. c.Candidates])
            .Select(candidate => TextChars.NormalizeHalfWidth(candidate, c.Clause.Reading)).ToList();

    /// <summary>text の position 文字目から candidate が続くか (<see cref="Align"/> の比べ方)。</summary>
    private static bool Matches(string text, int position, string candidate, string reading) =>
        candidate.Length > 0 && position + candidate.Length <= text.Length && (reading.Any(char.IsAsciiLetterOrDigit)
            ? TextChars.NormalizeHalfWidth(text.Substring(position, candidate.Length), reading) == candidate
            : text.AsSpan(position, candidate.Length).SequenceEqual(candidate));

    // BuildNow が文節の幅を Mozc の幅から変える文字数の上限と、幅を変える文節の数の上限。
    // 幅を 1 つ試すたびに Mozc に 1 回 (その幅の読みの変換) 頼み、幅が決まったら残りの読みの変換をもう 1 回頼む
    private const int MaxWidthChange = 3, MaxResizedClauses = 3;

    /// <summary>
    /// answer を、Mozc の文節ごとの候補を 1 つずつ選んでつなげて作れるなら、その文節の並び (候補つき。前の文脈なし)。
    /// 作れなければ <see cref="ClauseBuild.Unbuildable"/>、途中の変換 (最初の変換か、幅を変えた部分の変換) に Mozc が答えなければ <see cref="ClauseBuild.Unanswered"/>。
    /// 文節の区切りは、作れる所までは Mozc の区切りのまま使う。answer の続きを候補に持たない文節に当たったら、その文節の読みを Mozc の幅の近くで切った部分だけを
    /// Mozc に変換させて、answer の続きを作れる幅を探す。幅が決まったら、残りの読みを Mozc に変換させて続ける (残りの区切りは Mozc が決める)。
    /// Mozc の区切りと答えの区切りが違う (ひるどきに を 昼時に と 昼|どきに) ときも、Mozc の候補にある語だけで作る。
    /// Mozc が答えるまで待つので、入力スレッドでは呼ばない。
    /// </summary>
    internal ClauseBuild BuildNow(string hiragana, string answer)
    {
        var built = new List<ConversionClause>();
        var offset = 0;
        var position = 0;
        var resized = 0;
        // 読みの offset 文字目から後ろを Mozc が変換した文節のうち、まだ使っていないもの
        IEnumerable<(ConversionClause Clause, IReadOnlyList<string> Candidates)>? rest = null;
        while (true)
        {
            if (offset == hiragana.Length) return position == answer.Length ? new ClauseBuild.Built(built) : new ClauseBuild.Unbuildable();
            if (rest is null)
            {
                if (Request("", hiragana[offset..]) is not { } segments) return new ClauseBuild.Unanswered();
                rest = WithCandidates(segments) ?? [];
            }
            if (rest.ToList() is not [var first, ..] clauses) return new ClauseBuild.Unbuildable();
            if (Align(clauses, answer[position..]) is { } aligned) return new ClauseBuild.Built([.. built, .. aligned]);
            IReadOnlyList<ConversionClause>? next = Longest([first]) is { } same ? same : null;
            if (next is not null) rest = clauses.Skip(1);
            else
            {
                // 答えの続きを候補に持たない文節は、読みを切る幅を変えて、その部分だけを変換させて探す
                if (++resized > MaxResizedClauses) return new ClauseBuild.Unbuildable();
                foreach (var width in Trials(first.Clause.Reading.Length, hiragana.Length - offset))
                {
                    if (Request("", hiragana.Substring(offset, width)) is not { } segments) return new ClauseBuild.Unanswered();
                    if (WithCandidates(segments) is { } part && Longest(part) is { } found)
                    {
                        next = found;
                        break;
                    }
                }
                if (next is null) return new ClauseBuild.Unbuildable();
                rest = null;
            }
            built.AddRange(next);
            offset += next.Sum(c => c.Reading.Length);
            position += next.Sum(c => c.Text.Length);
        }

        // 文節の並び (読みの一部を変換したもの) で作れる、answer の続きのうちいちばん長いもの
        IReadOnlyList<ConversionClause>? Longest(IReadOnlyList<(ConversionClause Clause, IReadOnlyList<string> Candidates)> part)
        {
            for (var length = answer.Length - position; length > 0; length--)
                if (Align(part, answer.Substring(position, length)) is { } aligned) return aligned;
            return null;
        }

        // 試す幅: Mozc の幅に近い順 (同じ近さなら短い方から)。1 文字から残りの読みの長さまで
        static IEnumerable<int> Trials(int width, int remaining)
        {
            for (var distance = 1; distance <= MaxWidthChange; distance++)
                foreach (var candidate in new[] { width - distance, width + distance })
                    if (candidate >= 1 && candidate <= remaining) yield return candidate;
        }
    }

    private static List<(ConversionClause Clause, IReadOnlyList<string> Candidates)>? WithCandidates(List<(string Reading, IReadOnlyList<string> Candidates, bool UserWord)>? segments) =>
        segments is { Count: > 0 }
            ? segments.Select(s => (new ConversionClause(s.Reading, (s.Candidates.Count > 0 ? s.Candidates[0] : null) ?? s.Reading) { UserWord = s.UserWord }, s.Candidates)).ToList()
            : null;

    /// <summary>
    /// Mozc のユーザー辞書を、words の語 (読み・語・品詞名) で入れ替える。入れ替えて変換に使えるようになったら true。
    /// 受け取っていない Mozc (送るのに失敗した・起動し直した) には、次の要求の前に送る。
    /// Mozc の応答を待つので、入力スレッドでは呼ばない。
    /// </summary>
    public bool SetUserDictionary(IReadOnlyList<(string Reading, string Word, string Pos)> words)
    {
        lock (_gate)
        {
            if (_disposed) return false;
            _dictionary = words;
            _dictionaryLaunch = -1;
            // 前の語での結果を控えから使わない (送るのに失敗しても、次の変換で送り直す)
            ClearCache();
            if (!IsAvailable) return false;
            if (_engine.Start()) return DeliverDictionary();
            Fail();
            return false;
        }
    }

    // _dictionary を、まだ受け取っていない動いている Mozc に送る (_gate の中で呼ぶ)。受け取ったら true
    private bool DeliverDictionary()
    {
        if (_dictionary is not { } dictionary) return false;
        if (_dictionaryLaunch == _engine.Launches) return true;
        switch (_engine.SetUserDictionary(dictionary))
        {
            case true:
                _dictionaryLaunch = _engine.Launches;
                _failures = 0;
                // 登録した語で候補が変わるので、控えを捨てる
                ClearCache();
                return true;
            case null:
                // 答えなかった。次の要求の前に送り直す
                Fail();
                return false;
            case false:
                // 受け取れない語。送り直しても同じなので送らない
                Diagnostics.Log.Warn("Mozc がユーザー辞書を受け取りませんでした。登録した語が変換に出ません。");
                _dictionary = null;
                return false;
        }
    }

    /// <summary>
    /// 文字列 (漢字かな混じり) の読み (ひらがな)。かなだけなら Mozc に聞かない。逆変換できなければ null。
    /// 再変換とユーザー辞書の登録で呼ぶ。キャッシュせず、Mozc の応答を待つ。
    /// </summary>
    public string? Reading(string text)
    {
        if (text.All(c => KanaChars.IsHiraganaOrLongMark(c) || KanaChars.IsKatakana(c))) return KanaChars.ToHiragana(text);
        if (string.IsNullOrWhiteSpace(text) || !IsAvailable) return null;
        lock (_gate)
        {
            if (_disposed) return null;
            return Ask(engine => engine.Reading(text)) is { Length: > 0 } reading ? reading : null;
        }
    }

    /// <summary>Mozc に 1 つ頼む (_gate の中で呼ぶ)。失敗したら・起動しているあいだは null。</summary>
    private T? Ask<T>(Func<IMozcEngine, T?> request) where T : class
    {
        if (!_engine.Start())
        {
            Fail();
            return null;
        }
        // 受け取っていない Mozc には、先にユーザー辞書を送る。答えなかったら要求は送らない (辞書の無い結果を控えない。次の要求で送り直す)
        if (_dictionary is not null && !DeliverDictionary() && _dictionary is not null) return null;
        var started = Stopwatch.GetTimestamp();
        var answer = request(_engine);
        _helperCalls++;
        _helperTicks += Stopwatch.GetTimestamp() - started;
        if (answer is null) Fail();
        else _failures = 0;
        return answer;
    }

    /// <summary>入力スレッドからの問い合わせ。キャッシュに無ければワーカーに頼み、deadline まで待つ。</summary>
    private List<(string Reading, IReadOnlyList<string> Candidates, bool UserWord)>? Query(string context, string reading, Deadline deadline)
    {
        if (string.IsNullOrEmpty(reading) || !IsAvailable) return null;
        var request = (context, reading);
        while (true)
        {
            long clears;
            lock (_resultsGate) clears = _cacheClears;
            if (TryCached(request, out var result)) return result;
            _worker.Submit(request);
            if (!_worker.Wait(request, deadline)) return null;
            if (TryCached(request, out result)) return result;
            // 答えを控えてから読むまでに控えを捨てられた (ユーザー辞書を渡した) なら、頼み直す。失敗 (控えに入らない) は頼み直さない
            lock (_resultsGate)
            {
                if (_cacheClears == clears) return null;
            }
        }
    }

    /// <summary>Query と同じ答えのうち、キャッシュにあるもの。ワーカーには頼まない。依頼ではないので、控えの使い回し (Statistics) に数えない。</summary>
    private List<(string Reading, IReadOnlyList<string> Candidates, bool UserWord)>? Peek(string context, string reading) =>
        !string.IsNullOrEmpty(reading) && IsAvailable && TryCached((context, reading), out var result, counted: false) ? result : null;

    private bool TryCached((string Context, string Reading) request, out List<(string Reading, IReadOnlyList<string> Candidates, bool UserWord)>? result, bool counted = true)
    {
        result = null;
        if (_disposed) return false;
        lock (_resultsGate)
        {
            if (!_conversions.TryGetValue(request.Context + "\t" + request.Reading, out result)) return false;
            if (counted)
            {
                _requests++;
                _cacheHits++;
            }
            return true;
        }
    }

    private void ProcessBackground((string Context, string Reading) request)
    {
        // 読みが空の要求は WarmUp。起動だけして知らせる
        if (request.Reading.Length == 0)
        {
            if (StartNow()) ResultReady?.Invoke();
            return;
        }
        Request(request.Context, request.Reading);
        // 失敗 (キャッシュに入らない) は知らせない。知らせると再描画がまた同じ要求を出して、失敗のたびに繰り返す
        bool cached;
        lock (_resultsGate) cached = _conversions.ContainsKey(request.Context + "\t" + request.Reading);
        if (cached) ResultReady?.Invoke();
    }

    private bool StartNow()
    {
        lock (_gate)
        {
            if (_disposed || !IsAvailable) return false;
            if (_engine.Start()) return true;
            Fail();
            return false;
        }
    }

    private List<(string Reading, IReadOnlyList<string> Candidates, bool UserWord)>? Request(string context, string reading)
    {
        if (string.IsNullOrEmpty(reading) || !IsAvailable) return null;
        lock (_gate)
        {
            if (_disposed) return null;
            // ライブ変換は 1 キーごとに同じ読みを何度も変換し直すので、同じ頼み方の結果は使い回す。
            var key = context + "\t" + reading;
            lock (_resultsGate)
            {
                _requests++;
                if (_conversions.TryGetValue(key, out var known))
                {
                    _cacheHits++;
                    return known;
                }
            }
            if (Ask(engine => engine.Convert(context, reading)) is not { } answer) return null;
            if (answer.Count == 0) return Remember(key, null);
            var segments = new List<(string, IReadOnlyList<string>, bool)>();
            foreach (var (segmentReading, found, userWord) in answer)
            {
                if (segmentReading.Length == 0) continue;
                segments.Add((segmentReading, found.Where(c => c.Length > 0).Distinct().ToList(), userWord));
            }
            return Remember(key, segments);
        }
    }

    /// <summary>変換の結果のキャッシュを捨てる (前の入力のキャッシュを次の入力に持ち越さない。テストで文ごとに使う)。</summary>
    public void ClearCache()
    {
        lock (_resultsGate)
        {
            _conversions.Clear();
            _cacheClears++;
        }
    }

    /// <summary>変換の控えの使い回しと、Mozc への問い合わせの回数・時間 (性能の計測用)。入力した文字は含まない。</summary>
    internal MozcStatistics Statistics()
    {
        lock (_gate)
        {
            var workingSet = _engine.WorkingSet;
            lock (_resultsGate)
            {
                return new MozcStatistics(_requests, _cacheHits, _helperCalls,
                    Stopwatch.GetElapsedTime(0, _helperTicks), workingSet);
            }
        }
    }

    /// <summary>変換の結果を覚えておく。</summary>
    private List<(string Reading, IReadOnlyList<string> Candidates, bool UserWord)>? Remember(string key, List<(string Reading, IReadOnlyList<string> Candidates, bool UserWord)>? segments)
    {
        lock (_resultsGate)
        {
            if (_conversions.Count > 512) _conversions.Clear();
            _conversions[key] = segments;
        }
        return segments;
    }


    private void Fail()
    {
        if (++_failures >= 3) Interlocked.Exchange(ref _gaveUpAt, _time.GetTimestamp());
        _engine.Reset();
    }

    /// <summary>起動しておく (最初の変換で待たないように)。</summary>
    public void WarmUp() => _worker.Submit(("", ""));

    public void Dispose()
    {
        _worker.Dispose();
        lock (_gate)
        {
            _disposed = true;
            _engine.Dispose();
        }
    }
}

/// <summary>
/// MozcConverter の計測値 (起動してからの合計)。Requests / CacheHits は変換、
/// HelperCalls / HelperTime は Mozc とのやり取り (変換・逆変換)、HelperWorkingSet は Mozc の使っているメモリ (起動していなければ 0)。
/// </summary>
internal readonly record struct MozcStatistics(long Requests, long CacheHits, long HelperCalls, TimeSpan HelperTime, long HelperWorkingSet);
