// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Engines;

namespace Meltype.Conversion;

/// <summary>Composition が変換エンジンに頼む用途。Zenzai の使い方と頼む順番は、変換サービスが用途から決める。</summary>
internal enum ConversionUse
{
    /// <summary>本命の文 (区切りの 1 番目の案) と、文節の区切りを変えた読み。</summary>
    Sentence,

    /// <summary>後から届いた変換結果を反映できるフロントで、候補一覧を開くときの本命の文。</summary>
    Opening,

    /// <summary>英日の区切りの 2 番目以降の案。</summary>
    Alternative,

    /// <summary>その読みだけの変換 (前の文脈なし)。文節の候補に足す答えと、答えの一覧を持たない文節の候補の一覧に使う。</summary>
    Standalone,
}

/// <summary>
/// Composition と変換エンジンの間に置く変換サービス。Composition は用途と待つ時刻だけを渡し、Zenzai の使い方 (<see cref="ZenzaiUse"/>) はここで決める。
/// 状態を持たない (答えのキャッシュは変換エンジンが持つ)。
/// </summary>
internal sealed class ConversionService(IKanjiConverter converter)
{
    /// <summary>
    /// 読みを文節に区切って変換する (待つのは deadline まで)。変換できなければ (変換エンジンが使えない・deadline までに答えが無い) null。
    /// 答えが後から届いたら、変換エンジンの ResultReady で知らせる。
    /// </summary>
    public IReadOnlyList<ConversionClause>? Convert(string kana, string? before, ConversionUse use, Deadline deadline) =>
        converter.Convert(Request(kana, before, Zenzai(use), deadline));

    /// <summary>
    /// 答えを後から受け取れるフロントで、打っている間に見せる答えの問い合わせ。待たず、本命の文は Mozc と Zenzai の答えが揃うまで読み全体の答えを使わない
    /// (<see cref="ZenzaiUse.Require"/>)。Prefer では、読みが伸びるたびに Mozc の答えを見せてから Zenzai の答えに替えるので、見せた漢字が揺れる。
    /// cachedOnly なら変換エンジンには頼まず、変換エンジンのキャッシュにある答えだけを見る。reading の問い合わせに答えがあったかは <see cref="LiveQuery.Outcome"/>。
    /// </summary>
    public LiveQuery Live(string reading, bool cachedOnly) => new(this, reading, cachedOnly);

    private static ZenzaiUse Zenzai(ConversionUse use) => use switch
    {
        ConversionUse.Opening => ZenzaiUse.PreferReady,
        ConversionUse.Sentence => ZenzaiUse.Prefer,
        // 別案・その読みだけの変換は Zenzai に頼まない (ConversionRequest.Zenzai)
        ConversionUse.Alternative or ConversionUse.Standalone => ZenzaiUse.MozcOnly,
        var other => throw new InvalidOperationException($"不明な ConversionUse: {other}"),
    };

    private static ConversionRequest Request(string kana, string? before, ZenzaiUse zenzai, Deadline deadline) =>
        new(kana, string.IsNullOrEmpty(before) ? null : before) { Zenzai = zenzai, Deadline = deadline };

    private IReadOnlyList<ConversionClause>? Ask(ConversionRequest request, bool cachedOnly) =>
        cachedOnly ? converter.Cached(request) : converter.Convert(request);

    /// <summary><see cref="Live"/> の問い合わせ。1 回の文節の組み立ての中だけで使う。</summary>
    internal sealed class LiveQuery(ConversionService service, string reading, bool cachedOnly)
    {
        /// <summary>読み全体 (reading) の問い合わせの結果。答えを直す処理がほかの読みを頼んでも、その結果では決めない。</summary>
        public LiveOutcome Outcome { get; private set; } = LiveOutcome.NotAsked;

        public IReadOnlyList<ConversionClause>? Convert(string kana, string? before, ConversionUse use)
        {
            var request = Request(kana, before, use == ConversionUse.Sentence ? ZenzaiUse.Require : Zenzai(use), Deadline.Expired);
            var answer = service.Ask(request, cachedOnly);
            if (kana == reading && Outcome != LiveOutcome.Answered) Outcome = answer is null ? LiveOutcome.Missed : LiveOutcome.Answered;
            return answer;
        }
    }
}

/// <summary><see cref="ConversionService.LiveQuery"/> の、読み全体の問い合わせの結果。</summary>
internal enum LiveOutcome
{
    /// <summary>読み全体を 1 つの問い合わせにしなかった (打った英字・記号で区切った読み)。</summary>
    NotAsked,
    Answered,
    Missed,
}
