// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using Meltype.Conversion.Utility;
using Meltype.Dictionary;
using Meltype.Libraries.Chars;
using Meltype.Notation;

namespace Meltype.Conversion;

/// <summary>
/// 変換中の文節。種類は直和で、すべての種類で場合分けするときは <see cref="Match"/> を使う。書き換えず、作る間も with で新しい文節にする。
/// 文節は参照で見分ける (Composition の ConversionEdits の操作と Conversion.Expansions の一覧は文節の参照に付く) ので、
/// 同じ中身の文節も別の文節として比べる。
/// </summary>
/// <param name="Reading">読み。英語の文節と、打った英字のままのユーティリティ変換の文節 (<see cref="Fixed.Typed"/>) は、打った英字。</param>
/// <param name="Built">
/// 文節を作るときに並べた候補。同じ文字の候補は持たない:
/// 選んでいる候補は文字 (Composition の ClauseEdit.Choice) で持つので、同じ文字が 2 つあると ↓ で同じ文字に進んで先へ進めない。
/// 足す所はどこも一覧にある文字を飛ばし、ユーティリティ変換の候補は <see cref="UtilityConversions.Convert"/> が最初の 1 つにまとめる。
/// </param>
internal abstract record Clause(string Reading, IReadOnlyList<string> Built)
{
    internal abstract T Match<T>(Cases<T> cases);

    internal readonly record struct Cases<T>
    {
        public required Func<Japanese, T> Japanese { get; init; }
        public required Func<English, T> English { get; init; }
        public required Func<Fixed, T> Fixed { get; init; }
        public required Func<Whole, T> Whole { get; init; }
        public required Func<Rewritten, T> Rewritten { get; init; }
    }

    /// <summary>日本語の文節。Engine は文の中での変換結果 (変換エンジンの答え・ユーザー辞書の語) で、その読みだけの変換などの候補をこの後ろに並べる。</summary>
    public sealed record Japanese(string Reading, IReadOnlyList<string> Built) : Clause(Reading, Built)
    {
        public string? EngineAnswer { get; init; }

        /// <summary>変換エンジンがこの文節と一緒に返した候補 (変換エンジンの答えが無ければ null)。入力中の文節の候補に使う。</summary>
        public IReadOnlyList<string>? EngineCandidates { get; init; }

        /// <summary>変換エンジンが返したときの Zenzai の答え (Zenzai の答えでなければ null)。今の文字列がこれと同じなら説明に「Zenzai」と出し、候補の一覧ではこの候補に注記を付ける。</summary>
        public string? Zenzai { get; init; }

        /// <summary>変換エンジンの答えが、Mozc がユーザー辞書の語を含む候補にした文節か (<see cref="Engines.ConversionClause.UserWord"/>)。</summary>
        public bool UserWord { get; init; }

        internal override T Match<T>(Cases<T> cases) => cases.Japanese(this);
    }

    /// <summary>英語と判定した語の文節。RomajiKana は打った英字をローマ字として読んだかな (thin → てぃん) で、文節の区切りを動かすときに日本語の文節として読み直すのに使う。</summary>
    public sealed record English(string Reading, IReadOnlyList<string> Built) : Clause(Reading, Built)
    {
        public string? RomajiKana { get; init; }

        internal override T Match<T>(Cases<T> cases) => cases.English(this);
    }

    /// <summary>
    /// ユーティリティ変換の Replace の文節。候補を足さず、変換エンジンの一覧も頼まない。Typed は読みが打った英字か (読みの決まらない変換: uuid())。
    /// FixedNotes・FixedColors は候補と同じ順・件数の注記と色見本 (#rrggbbaa)。
    /// </summary>
    public sealed record Fixed(string Reading, bool Typed, IReadOnlyList<string> Built) : Clause(Reading, Built)
    {
        public IReadOnlyList<CandidateNote>? FixedNotes { get; init; }

        public IReadOnlyList<string?>? FixedColors { get; init; }

        internal override T Match<T>(Cases<T> cases) => cases.Fixed(this);
    }

    /// <summary>英日の区切りの案ごとの文を候補にした、文全体の文節。Alternatives は候補の文 → その案の文節。</summary>
    public sealed record Whole(string Reading, IReadOnlyList<string> Built, IReadOnlyDictionary<string, IReadOnlyList<Clause>> Alternatives) : Clause(Reading, Built)
    {
        internal override T Match<T>(Cases<T> cases) => cases.Whole(this);
    }

    /// <summary>
    /// 書き換えの規則 (Meltype.Rewriting の敬語など) で書き換えた文節。Built は書き換えた形の候補と元の文字 (最後)。Original は書き換える前の文節で、
    /// 元の文字を選んで確定したら、この文節に分けて確定・学習する (Composition の CompositionCommit.SplitRewritten)。InEnglish は書き換えた形が英語か。
    /// </summary>
    public sealed record Rewritten(string Reading, IReadOnlyList<string> Built, IReadOnlyList<Clause> Original, bool InEnglish) : Clause(Reading, Built)
    {
        /// <summary>元の文字 (書き換える前の文節の最初の候補をつなげたもの)。</summary>
        public string OriginalText => string.Concat(Original.Select(c => c.First));

        internal override T Match<T>(Cases<T> cases) => cases.Rewritten(this);
    }

    /// <summary>英字のまま見せる文節か (英語の文節と、読みが打った英字のユーティリティ変換の文節・英語に書き換えた文節)。</summary>
    public bool IsEnglish => Match(new Cases<bool> { Japanese = _ => false, English = _ => true, Fixed = f => f.Typed, Whole = _ => false, Rewritten = r => r.InEnglish });

    /// <summary>
    /// 1 つのまとまりとして選んで確定する文節か (ユーティリティ変換の Replace の文節・書き換えた文節)。区切りを動かさず、候補を足さず、変換エンジンの一覧も頼まない (候補は Built だけ)。
    /// 書き換えた文節は、ほかの文節の区切りを動かしても食い込ませず、文節だけに当てる F6〜F10・Esc でも形を変えない。
    /// </summary>
    public bool IsUnit => Match(new Cases<bool> { Japanese = _ => false, English = _ => false, Fixed = _ => true, Whole = _ => false, Rewritten = _ => true });

    /// <summary>最初の候補 (文節を作るときに決めた、見せる文字)。選んでいる候補は Composition の ChosenClause.Text。</summary>
    public string First => Built[0];

    /// <summary>日本語の文節の、文の中での変換結果。ほかの種類は null。</summary>
    public string? Engine => (this as Japanese)?.EngineAnswer;

    /// <summary>日本語の文節の Zenzai の答え。ほかの種類は null。</summary>
    public string? ZenzaiText => (this as Japanese)?.Zenzai;

    /// <summary>英語の文節をローマ字として読んだかな。ほかの種類は null。</summary>
    public string? Kana => (this as English)?.RomajiKana;

    /// <summary>ユーティリティ変換の文節の注記。null なら候補から決める (Composition の ConvertingPresentation.CandidateNotes)。</summary>
    public IReadOnlyList<CandidateNote>? Notes => (this as Fixed)?.FixedNotes;

    /// <summary>ユーティリティ変換の文節の色見本。無ければ null。</summary>
    public IReadOnlyList<string?>? Colors => (this as Fixed)?.FixedColors;

    /// <summary>
    /// 最初に並ぶ候補の数。ユーティリティ変換の Prepend と、選ぶ回数を覚えて上げた候補の前に、変換エンジンの候補を割り込ませない
    /// (先頭に足した漢字の間に 言偏にふるとり が入らないように)。
    /// </summary>
    public int Leading { get; init; }

    /// <summary>
    /// ユーティリティ変換の候補と、その候補を出す書式の ID (<see cref="UtilityCandidates.RankingKeys"/>)。候補を足した順に並べる
    /// (いちばん多く選んだ書式が同じ回数なら、先に並んだ候補を上げる: <see cref="Sentences"/> の WithUtility)。
    /// </summary>
    public ImmutableList<(string Text, IReadOnlyList<UtilityFormat> Formats)> UtilityRankingKeys { get; init; } = [];

    /// <summary>候補のうち、選んでも学習しないユーティリティ変換の候補 (<see cref="UtilityCandidates.NotLearned"/>)。</summary>
    public ImmutableHashSet<string> NotLearned { get; init; } = [];

    /// <summary>この文節の読みを打ったときの英字 (あぴ → api)。分からなければ null。</summary>
    public string? Raw { get; init; }

    /// <summary>候補のうち英訳 (複雑な → complex) のもの。</summary>
    public ImmutableHashSet<string> Translations { get; init; } = [];

    public virtual bool Equals(Clause? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
}

/// <summary>文節の候補の見せる文字。表示・確定・変換エンジンの答えの直しが、同じ形にする。</summary>
internal static class ClauseText
{
    /// <summary>文節 clause の候補 candidate の文字。文全体の文節の案は、確定と同じく案の文節 (それぞれ最初の候補) から作る (Composition の ConversionStart.SplitWholeSentence)。</summary>
    /// <remarks>英語の文節のかな・漢字の入った候補 (ハロー・midiか) は日本語の区間にする (英単語の前後の空白は、日本語の区間の中の英字の並びの前後に入る)。</remarks>
    internal static ComposedText Candidate(Clause clause, string candidate) =>
        clause is Clause.Whole whole && whole.Alternatives.TryGetValue(candidate, out var clauses) ? ComposedText.Concat(clauses.Select(c => Candidate(c, c.First)))
        : clause.IsEnglish && !TextChars.IsJapaneseText(candidate) ? ComposedText.English(candidate)
        : clause.IsEnglish ? ComposedText.Of(SpanKind.Japanese, candidate)
        : ComposedText.Converted(clause.Reading, candidate);
}
