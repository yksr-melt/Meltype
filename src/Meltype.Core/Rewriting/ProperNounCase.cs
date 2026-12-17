// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Rewriting;

/// <summary>
/// すべて小文字で打った固有名詞の大文字・小文字 (iphone → iPhone)。書き換えるのは英語の文節 (<see cref="RewriteClauseKind.English"/>) だけ。
/// ほかの書き換えと違い、ユーザーが元の小文字を選んで確定したら覚えて次から直さない (覚えるのは <c>CompositionLearning</c>、読むのは <see cref="TypedContext.ProperNoun"/>)。
/// 引用符・コードの中の語 (require('jquery')・image = "mysql"・`jquery`) は直さない (<see cref="TypedContext.Quoted"/>)。パッケージ・イメージなどの名前を小文字で書く所で、大文字に直すと動かなくなる。
/// </summary>
internal static class ProperNounCase
{
    public static IEnumerable<Rewrite> Propose(IReadOnlyList<RewriteClause> clauses, TypedContext context)
    {
        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses[i].Kind != RewriteClauseKind.English || IsDotConnected(clauses, i) || context.ProperNoun(clauses[i].Text) is not { } recased) continue;
            if (context.Quoted?.Invoke(string.Concat(clauses.Take(i).Select(c => c.Text))) == true) continue;
            yield return new Rewrite(i, 1, [recased], RewriteClauseKind.English);
        }
    }

    /// <summary>前後の文節と . でつながったドメイン・識別子の一部 (github.com・google.github) か。文末の句点 (github.) や連続する . は含めない。</summary>
    private static bool IsDotConnected(IReadOnlyList<RewriteClause> clauses, int i) =>
        i >= 2 && clauses[i - 1].Text == "." && clauses[i - 2].Text is [.., var previous] && char.IsAsciiLetterOrDigit(previous) ||
        i + 2 < clauses.Count && clauses[i + 1].Text == "." && clauses[i + 2].Text is [var next, ..] && char.IsAsciiLetterOrDigit(next);
}
