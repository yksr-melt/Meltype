// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Engines;

namespace Meltype.Conversion;

/// <summary>Composition が変換エンジンに頼む用途。Zenzai の使い方と頼む順番は、変換サービスが用途から決める。</summary>
internal enum ConversionUse
{
    /// <summary>本命の文 (区切りの 1 番目の案) と、文節の区切りを変えた読み。</summary>
    Sentence,

    /// <summary>英日の区切りの 2 番目以降の案。</summary>
    Alternative,

    /// <summary>文の中での変換結果がある文節の候補に足す、その読みだけの変換 (前の文脈なし)。</summary>
    Standalone,
}

/// <summary>
/// Composition と変換エンジンの間に置く変換サービス。Composition は用途と待つ時刻だけを渡し、Zenzai の使い方 (<see cref="ZenzaiUse"/>) と、
/// 打っている間に見せる答えの控えは、ここに閉じ込める。見せた答えの控えを持つので、入力の本体 (ImeHost) ごとに作る。
/// </summary>
/// <param name="candidates">読みの候補の一覧 (Mozc。deadline まで待つ)。null なら変換エンジンの一覧を足さない。</param>
internal sealed class ConversionService(IKanjiConverter converter, Func<string, Deadline, IReadOnlyList<string>>? candidates = null)
{
    /// <summary>
    /// 打っている間に見せた答え (<see cref="Shown"/> で問い合わせたもの)。<see cref="Accept"/> まで同じ問い合わせには同じ答えを返し、変換エンジンに頼み直さない。
    /// Mozc・Zenzai は最後に頼まれた 1 件だけを処理する (LatestRequestWorker) ので、頼み直すと答えの届く順が変わる。
    /// 件数の上限は無い。入力を始めたときと答えが届くたびに <see cref="Accept"/> で空にするので、1 回の入力の打鍵の数までしか増えない。
    /// </summary>
    private readonly Dictionary<(string Kana, string? Before, ZenzaiUse Zenzai, bool CachedOnly), IReadOnlyList<ConversionClause>?> _shown = [];

    /// <summary>変換エンジンが候補の一覧を出せるか。</summary>
    public bool HasCandidates => candidates is not null;

    /// <summary>
    /// 読みを文節に区切って変換する (待つのは deadline まで)。変換できなければ (変換エンジンが使えない・deadline までに答えが無い) null。
    /// 答えが後から届いたら、変換エンジンの ResultReady で知らせる。
    /// </summary>
    public IReadOnlyList<ConversionClause>? Convert(string kana, string? before, ConversionUse use, Deadline deadline) =>
        converter.Convert(Request(kana, before, Zenzai(use), deadline));

    /// <summary>読みの候補の一覧 (deadline まで待つ)。時間がかかることがあるので、候補を切り替え始めたときだけ呼ぶ。<see cref="HasCandidates"/> が false なら空。</summary>
    public IReadOnlyList<string> Candidates(string reading, Deadline deadline) => candidates?.Invoke(reading, deadline) ?? [];

    /// <summary>
    /// 打っている間に見せる答えの問い合わせ。返した view を通した問い合わせは、<see cref="Accept"/> まで同じ問い合わせに同じ答えを返す。
    /// waitUntil が null (答えを後から受け取れるフロント) なら待たず、本命の文は Mozc と Zenzai の答えが揃うまで読み全体の答えを使わない (<see cref="ZenzaiUse.Require"/>)。
    /// Prefer では、読みが伸びるたびに Mozc の答えを見せてから Zenzai の答えに替えるので、見せた漢字が揺れる。waitUntil があれば、その時刻まで待つ。
    /// cachedOnly なら変換エンジンには頼まず、変換エンジンの控えにある答えだけを見る。reading の問い合わせに答えがあったかは view の <see cref="ShownView.Outcome"/>。
    /// peek なら、前に見せた答え (<see cref="Accept"/> の後に同じ問い合わせをしたもの) だけを読み、変換エンジンには触れない。見せていない問い合わせがあれば view の <see cref="ShownView.Unseen"/>。
    /// </summary>
    public ShownView Shown(string reading, bool cachedOnly, Deadline? waitUntil, bool peek = false) => new(this, reading, cachedOnly, waitUntil, peek);

    /// <summary>後から届いた答えを、打っている間に見せる答えにする (入力スレッドで、答えが届いたときと入力を始めるときに呼ぶ)。</summary>
    public void Accept() => _shown.Clear();

    private static ZenzaiUse Zenzai(ConversionUse use) => use switch
    {
        ConversionUse.Sentence => ZenzaiUse.Prefer,
        // 別案・その読みだけの変換は Zenzai に頼まない (ConversionRequest.Zenzai)
        ConversionUse.Alternative or ConversionUse.Standalone => ZenzaiUse.MozcOnly,
        var other => throw new InvalidOperationException($"不明な ConversionUse: {other}"),
    };

    private static ConversionRequest Request(string kana, string? before, ZenzaiUse zenzai, Deadline deadline) =>
        new(kana, string.IsNullOrEmpty(before) ? null : before) { Zenzai = zenzai, Deadline = deadline };

    private IReadOnlyList<ConversionClause>? Ask(ConversionRequest request, bool cachedOnly) =>
        cachedOnly ? converter.Cached(request) : converter.Convert(request);

    /// <summary><see cref="Shown"/> の問い合わせ。</summary>
    internal sealed class ShownView(ConversionService service, string reading, bool cachedOnly, Deadline? waitUntil, bool peek)
    {
        /// <summary>読み全体 (reading) の問い合わせの結果。答えを直す処理がほかの読みを頼んでも、その結果では決めない。</summary>
        public ShownOutcome Outcome { get; private set; } = ShownOutcome.NotAsked;

        /// <summary>peek で、見せていない問い合わせがあった (答えは null として返した)。</summary>
        public bool Unseen { get; private set; }

        public IReadOnlyList<ConversionClause>? Convert(string kana, string? before, ConversionUse use)
        {
            var zenzai = use == ConversionUse.Sentence && waitUntil is null ? ZenzaiUse.Require : Zenzai(use);
            var key = (kana, string.IsNullOrEmpty(before) ? null : before, zenzai, cachedOnly);
            if (!service._shown.TryGetValue(key, out var answer))
            {
                if (peek)
                {
                    Unseen = true;
                    return null;
                }
                var request = Request(kana, before, zenzai, waitUntil ?? Deadline.Expired);
                answer = service.Ask(request, cachedOnly);
                service._shown[key] = answer;
            }
            if (kana == reading && Outcome != ShownOutcome.Answered) Outcome = answer is null ? ShownOutcome.Missed : ShownOutcome.Answered;
            return answer;
        }
    }
}

/// <summary><see cref="ConversionService.ShownView"/> の、読み全体の問い合わせの結果。</summary>
internal enum ShownOutcome
{
    /// <summary>読み全体を 1 つの問い合わせにしなかった (打った英字・記号で区切った読み)。</summary>
    NotAsked,
    Answered,
    Missed,
}
