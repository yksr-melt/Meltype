// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Rewriting;

/// <summary>書き換えの規則に渡す文節と、書き換えた文節の種類。</summary>
internal enum RewriteClauseKind { Japanese, English, Protected }

/// <summary>
/// 書き換えの規則に渡す文節。入口が 2 つあり、渡す文節が違う。
/// <see cref="RewriteRules.Typed"/> は変換する前の区間 (英日の区間分けの 1 区間) で、Text は打った文字 (日本語の区間も打った英字)、Reading は空。
/// 区間の英語の表記は、後ろの日本語の区間をライブ変換するときに前の文字として変換エンジンに渡す (<c>TextComposer.SegmentClauses</c>) ので、
/// 変換した後の文節の並びには当てられない。固有名詞の規則が前後の語とのつながり (github.com) を見るのも、区間の打った英字。
/// <see cref="RewriteRules.Converted"/> は変換エンジンが返した文節で、Text は変換した文字、Reading はかなの読み。
/// </summary>
internal readonly record struct RewriteClause(RewriteClauseKind Kind, string Text, string Reading = "");

/// <summary>
/// <see cref="RewriteRules.Typed"/> の規則に渡す文脈。ProperNoun は打った語を固有名詞の表記に直した形 (直さない語なら null。ユーザーが小文字で確定した語は null)。
/// Quoted は、文節の並びの中で語より前に打った文字を受け取り、その後ろ (語の位置) が引用符・コードの中か。確定済みの文字を読むので、使う規則だけが呼ぶ。
/// </summary>
internal sealed record TypedContext(Func<string, string?> ProperNoun, Func<string, bool>? Quoted = null);

/// <summary><see cref="RewriteRules.Converted"/> の規則に渡す文脈。Before は文節の並びより前に確定した文字、Keigo は敬語に書き換えるか (設定「敬語モード」)。</summary>
internal sealed record ConvertedContext(string Before, bool Keigo);

/// <summary>
/// 書き換えの案: 文節の並びの Start から Count 文節を、種類 Kind の 1 文節にする。Texts は書き換えた形の候補 (先頭が書き換えた形。1 つ以上)。
/// 文節の数が変わる・別の文節に置き換わることがある (敬語の定型句・翻訳)。
/// 書き換えた文節は 1 つのまとまりで、区切りを動かしたり読み直したりしない。候補で元の文字に戻すか、書き換えたまま確定する。
/// </summary>
internal sealed record Rewrite(int Start, int Count, IReadOnlyList<string> Texts, RewriteClauseKind Kind)
{
    public string Text => Texts[0];
}

/// <summary>
/// 書き換えた文節。Original は書き換える前の文節 (書き換えていなければ 1 つで、Texts と Kind はその文節のまま)。
/// 書き換えた形は先頭の候補で、元の文字を後ろの候補に残す (<see cref="Candidates"/>)。
/// </summary>
internal sealed record Rewritten(IReadOnlyList<RewriteClause> Original, IReadOnlyList<string> Texts, RewriteClauseKind Kind)
{
    public string Text => Texts[0];

    /// <summary>候補の頭: 書き換えた形、元の文字。</summary>
    public IReadOnlyList<string> Candidates => [.. Texts.Append(string.Concat(Original.Select(c => c.Text))).Distinct()];
}

/// <summary>
/// 文節の並びを書き換える規則の列。見せ方の規則 (Meltype.Notation) と違い、書き換えた形は候補から元に戻せる。
/// 規則は書き換えの案を返し、元の文節を持つ・元の文字を候補に残すのはここだけで行う。書き換えた形は学習しない。
/// 例外: 固有名詞の規則だけは、ユーザーが元の小文字を選んで確定したことを覚え、次から直さない (<see cref="ProperNounCase"/>)。
/// <see cref="Typed"/> の規則が文節の数を変える (Count が 2 以上) ようになったら、区間と同じ数・順で使う Composition の呼び出し元
/// (<c>TextComposer.Rewritten</c>・<c>TypedSpans</c>・<c>EngineClauses.BuildClauses</c>・<c>ClauseCandidates.EnglishCandidates</c>) を直す。
/// </summary>
internal static class RewriteRules
{
    /// <summary>変換する前の区間の並びを書き換える (固有名詞の大文字・小文字)。</summary>
    public static IReadOnlyList<Rewritten> Typed(IReadOnlyList<RewriteClause> clauses, TypedContext context) =>
        Apply(clauses, ProperNounCase.Propose(clauses, context));

    /// <summary>変換エンジンが返した文節の並びを書き換える (敬語)。</summary>
    public static IReadOnlyList<Rewritten> Converted(IReadOnlyList<RewriteClause> clauses, ConvertedContext context) =>
        Apply(clauses, context.Keigo ? KeigoRule.Propose(clauses, context.Before) : []);

    /// <summary>clauses に案 proposals を当てた並び。案の Count が 1 未満・並びの外・ほかの案と重なるなら例外にする。</summary>
    private static List<Rewritten> Apply(IReadOnlyList<RewriteClause> clauses, IEnumerable<Rewrite> proposals)
    {
        var rewrites = proposals.OrderBy(r => r.Start).ToList();
        for (var i = 0; i < rewrites.Count; i++)
        {
            var rewrite = rewrites[i];
            if (rewrite.Count < 1 || rewrite.Texts.Count == 0 || rewrite.Start < 0 || rewrite.Start + rewrite.Count > clauses.Count)
                throw new InvalidOperationException($"書き換えの案が文節の並びの外か、書き換えた形が無い: {rewrite}");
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
                result.Add(new Rewritten([.. clauses.Skip(i).Take(rewrite.Count)], rewrite.Texts, rewrite.Kind));
                i += rewrite.Count;
            }
            else
            {
                result.Add(new Rewritten([clauses[i]], [clauses[i].Text], clauses[i].Kind));
                i++;
            }
        }
        return result;
    }

    /// <summary>ほかの文節とつながらない英語の 1 語 (予測の語・英語の文節の候補)。</summary>
    public static Rewritten Word(string word, TypedContext context) => Typed([new RewriteClause(RewriteClauseKind.English, word)], context)[0];
}
