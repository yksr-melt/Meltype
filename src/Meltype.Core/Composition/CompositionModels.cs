// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>
/// 予測変換の候補。Text は一覧に出す語、Before は選んだときに語の前に残す文字 (最後の文節の続きの候補なら前の文節の見えている文字、
/// 読み全体の続きの候補なら空)、Reading は語に置き換わる打ちかけの読み。
/// </summary>
internal sealed record Prediction(string Text, string Before, string Reading);

/// <summary>
/// 直前に確定した語。英語とも日本語とも読める語 (i, sushi) を文脈が分からないまま確定したとき、
/// 次の語で文脈がはっきりしたら確定し直す (I want: 「胃」→「I」)。キャレットが動いたら (ほかのキー・クリック) 無効。
/// </summary>
/// <param name="AfterEnglish">確定したとき、前が英語だった (Are + you)。英文の中の語なので、後ろが日本語でも日本語に直さない (#265)。</param>
internal sealed record CommitRecord(ComposedText Text, string Raw, bool English, bool SpaceIntended, bool AfterEnglish = false);

/// <summary>文節の候補の見せる文字。表示・確定・変換エンジンの答えの直しが、同じ形にする。</summary>
internal static class ClauseText
{
    /// <summary>文節 clause の候補 candidate の文字。文全体の文節の案は、確定と同じく案の文節から作る (<see cref="ConversionStart.SplitWholeSentence"/>)。</summary>
    /// <remarks>英語の文節のかな・漢字の入った候補 (ハロー・midiか) は日本語の区間にする (英単語の前後の空白は、日本語の区間の中の英字の並びの前後に入る)。</remarks>
    internal static ComposedText Candidate(Clause clause, string candidate) =>
        clause is Clause.Whole whole && whole.Alternatives.TryGetValue(candidate, out var clauses) ? Composed(clauses.Select(c => new ChosenClause(c, ClauseEdit.None)))
        : clause.IsEnglish && !NotationRules.HasJapanese(candidate) ? ComposedText.English(candidate)
        : clause.IsEnglish ? ComposedText.Of(SpanKind.Japanese, candidate)
        : ComposedText.Converted(clause.Reading, candidate);

    /// <summary>文節の文字。</summary>
    internal static ComposedText Composed(IEnumerable<ChosenClause> clauses) => ComposedText.Concat(clauses.Select(c => Candidate(c.Clause, c.Text)));
}
