// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Rewriting;

/// <summary>書き換えの規則に渡す文節と、書き換えた文節の種類。</summary>
internal enum RewriteClauseKind { Japanese, English, Protected }

/// <summary>
/// 書き換えの規則に渡す文節。Text は打った文字 (日本語の文節も打った英字)。
/// 文節は、変換する前の区間 (英日の区間分けの 1 区間) にする。区間の英語の表記は、後ろの日本語の区間をライブ変換するときに前の文字として変換エンジンに渡す
/// (<c>CompositionText.SegmentClauses</c>) ので、変換した後の文節の並びには当てられない。固有名詞の規則が前後の語とのつながり (github.com) を見るのも、
/// 区間の打った英字 (日本語の区間も) で、変換した後の文節は文節ごとの打った英字を持たない。
/// </summary>
internal readonly record struct RewriteClause(RewriteClauseKind Kind, string Text);

/// <summary>書き換えの規則に渡す文脈。ProperNoun は打った語を固有名詞の表記に直した形 (直さない語なら null。ユーザーが小文字で確定した語・コードの文字列の中は null)。</summary>
internal sealed record RewriteContext(Func<string, string?> ProperNoun);

/// <summary>書き換えの案: 文節の並びの Start から Count 文節を、種類 Kind の Text の 1 文節にする。</summary>
internal sealed record Rewrite(int Start, int Count, string Text, RewriteClauseKind Kind);

/// <summary>
/// 書き換えた文節。Original は書き換える前の文節 (書き換えていなければ 1 つで、Text と Kind はその文節のまま)。
/// 書き換えた形は先頭の候補で、元の文字を次の候補に残す (<see cref="Candidates"/>)。
/// </summary>
internal sealed record Rewritten(IReadOnlyList<RewriteClause> Original, string Text, RewriteClauseKind Kind)
{
    /// <summary>候補の頭: 書き換えた形、元の文字。</summary>
    public IReadOnlyList<string> Candidates => [.. new[] { Text, string.Concat(Original.Select(c => c.Text)) }.Distinct()];
}

/// <summary>
/// 文節の並びを書き換える規則の列 (固有名詞の大文字・小文字)。見せ方の規則 (Meltype.Notation) と違い、書き換えた形は候補から元に戻せる。
/// 規則は書き換えの案を返し、元の文節を持つ・元の文字を候補に残すのはここだけで行う。書き換えた形は学習しない。
/// 例外: 固有名詞の規則だけは、ユーザーが元の小文字を選んで確定したことを覚え、次から直さない (<see cref="ProperNounCase"/>)。
/// 文節の数を変える規則 (Count が 2 以上) を足すときは、区間と同じ数・順で使う Composition の呼び出し元
/// (<c>CompositionText.Rewritten</c>・<c>TypedSpans</c>・<c>EngineClauses.BuildClauses</c>・<c>ClauseCandidates.EnglishCandidates</c>) を直す。
/// </summary>
internal static class RewriteRules
{
    /// <summary>clauses を書き換えた並び。案の Count が 1 未満・並びの外・ほかの案と重なるなら例外にする。</summary>
    public static IReadOnlyList<Rewritten> Apply(IReadOnlyList<RewriteClause> clauses, RewriteContext context)
    {
        var rewrites = ProperNounCase.Propose(clauses, context).OrderBy(r => r.Start).ToList();
        for (var i = 0; i < rewrites.Count; i++)
        {
            var rewrite = rewrites[i];
            if (rewrite.Count < 1 || rewrite.Start < 0 || rewrite.Start + rewrite.Count > clauses.Count)
                throw new InvalidOperationException($"書き換えの案が文節の並びの外: {rewrite}");
            if (i > 0 && rewrites[i - 1].Start + rewrites[i - 1].Count > rewrite.Start)
                throw new InvalidOperationException($"書き換えの案が重なる: {rewrites[i - 1]} と {rewrite}");
        }
        var result = new List<Rewritten>(clauses.Count);
        var next = 0;
        for (var i = 0; i < clauses.Count;)
        {
            if (next < rewrites.Count && rewrites[next].Start == i)
            {
                var rewrite = rewrites[next++];
                result.Add(new Rewritten([.. clauses.Skip(i).Take(rewrite.Count)], rewrite.Text, rewrite.Kind));
                i += rewrite.Count;
            }
            else
            {
                result.Add(new Rewritten([clauses[i]], clauses[i].Text, clauses[i].Kind));
                i++;
            }
        }
        return result;
    }

    /// <summary>ほかの文節とつながらない英語の 1 語 (予測の語・英語の文節の候補)。</summary>
    public static Rewritten Word(string word, RewriteContext context) => Apply([new RewriteClause(RewriteClauseKind.English, word)], context)[0];
}
