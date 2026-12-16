// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Rewriting;

/// <summary>
/// すべて小文字で打った固有名詞の大文字・小文字 (iphone → iPhone)。書き換えるのは英語の文節 (<see cref="RewriteClauseKind.English"/>) だけ。
/// ほかの書き換えと違い、ユーザーが元の小文字を選んで確定したら覚えて次から直さない (覚えるのは <c>CompositionLearning</c>、読むのは <see cref="TypedContext.ProperNoun"/>)。
/// 引用符・Markdown のコードの中の語は直さない (<see cref="Quoted"/>)。
/// </summary>
internal static class ProperNounCase
{
    public static IEnumerable<Rewrite> Propose(IReadOnlyList<RewriteClause> clauses, TypedContext context)
    {
        string? before = null;
        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses[i].Kind != RewriteClauseKind.English || IsDotConnected(clauses, i) || context.ProperNoun(clauses[i].Text) is not { } recased) continue;
            before ??= context.Before?.Invoke() ?? "";
            if (Quoted(before + string.Concat(clauses.Take(i).Select(c => c.Text)))) continue;
            yield return new Rewrite(i, 1, [recased], RewriteClauseKind.English);
        }
    }

    /// <summary>前後の文節と . でつながったドメイン・識別子の一部 (github.com・google.github) か。文末の句点 (github.) や連続する . は含めない。</summary>
    private static bool IsDotConnected(IReadOnlyList<RewriteClause> clauses, int i) =>
        i >= 2 && clauses[i - 1].Text == "." && clauses[i - 2].Text is [.., var previous] && char.IsAsciiLetterOrDigit(previous) ||
        i + 2 < clauses.Count && clauses[i + 1].Text == "." && clauses[i + 2].Text is [var next, ..] && char.IsAsciiLetterOrDigit(next);

    /// <summary>
    /// before (語より前の文字) の後ろが、引用符 (" ' `) か Markdown のコードブロック (```) の中か。引用符の中はパッケージ・イメージなどの名前
    /// (require('jquery')・image = "mysql"・`jquery`) を小文字で書く所で、大文字に直すと動かなくなる。入力欄の種類によらず、打った文字だけで決める。
    /// 引用符は今の行で閉じていないもの。' は英字・数字の直後なら語の中 (don't) なので数えない。\ の次の文字は飛ばす。
    /// コードブロックは、before 全体で ``` が奇数個ならその中。
    /// </summary>
    internal static bool Quoted(string before)
    {
        var fences = 0;
        for (var at = before.IndexOf("```", StringComparison.Ordinal); at >= 0; at = before.IndexOf("```", at + 3, StringComparison.Ordinal)) fences++;
        if (fences % 2 == 1) return true;
        var line = before[(before.LastIndexOfAny(['\r', '\n']) + 1)..];
        char? quote = null;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quote is { } open)
            {
                if (c == '\\') i++;
                else if (c == open) quote = null;
                continue;
            }
            if (c is '"' or '`' || c == '\'' && !(i > 0 && char.IsLetterOrDigit(line[i - 1]))) quote = c;
        }
        return quote is not null;
    }
}
