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
    /// before (語より前の文字) の後ろが、引用符 (" ' `)・複数行の文字列 (""" ''')・Markdown のコードブロック (```) の中か。引用符の中はパッケージ・イメージなどの名前
    /// (require('jquery')・image = "mysql"・`jquery`) を小文字で書く所で、大文字に直すと動かなくなる。入力欄の種類によらず、打った文字だけで決める。
    /// before を先頭から読み、開きと閉じを順に追う。引用符・インラインコードは改行で終わり、複数行の文字列・コードブロックは同じ記号で閉じるまで続く。
    /// ' は英字・数字の直後なら語の中 (don't) なので数えない。引用符の中では \ の次の文字を飛ばす (` の中は飛ばさない)。
    /// ` は続けて打った数で開き、同じ数の ` で閉じる (Markdown の `` ` `` は、中に ` を書けるインラインコード)。
    /// コードの入力欄の文字列の判定 (Ime の LineContext.Classify・OpenBlock) と同じ決まりにする。片方を変えたら、もう片方も見る。
    /// </summary>
    internal static bool Quoted(string before)
    {
        string? block = null; // 開いている複数行の文字列・コードブロックの記号
        char? quote = null;   // 開いている引用符 (` はインラインコード)
        var ticks = 0;        // ` で開いたときの ` の数
        for (var i = 0; i < before.Length; i++)
        {
            var c = before[i];
            if (block is { } open)
            {
                if (string.CompareOrdinal(before, i, open, 0, open.Length) == 0)
                {
                    block = null;
                    i += open.Length - 1;
                }
                continue;
            }
            if (c is '\r' or '\n')
            {
                quote = null;
                continue;
            }
            if (quote is '`')
            {
                if (c == '`')
                {
                    var run = Run(before, i);
                    if (run == ticks) quote = null;
                    i += run - 1;
                }
                continue;
            }
            if (quote is { } q)
            {
                if (c == '\\') i++;
                else if (c == q) quote = null;
                continue;
            }
            if (BlockAt(before, i) is { } opened)
            {
                block = opened;
                i += opened.Length - 1;
                continue;
            }
            if (c == '`')
            {
                ticks = Run(before, i);
                quote = '`';
                i += ticks - 1;
            }
            else if (c == '"' || c == '\'' && !(i > 0 && char.IsLetterOrDigit(before[i - 1]))) quote = c;
        }
        return block is not null || quote is not null;
    }

    private static string? BlockAt(string text, int index)
    {
        foreach (var block in (ReadOnlySpan<string>)["```", "\"\"\"", "'''"])
            if (string.CompareOrdinal(text, index, block, 0, block.Length) == 0) return block;
        return null;
    }

    /// <summary>index から続く ` の数。</summary>
    private static int Run(string text, int index)
    {
        var end = index;
        while (end < text.Length && text[end] == '`') end++;
        return end - index;
    }
}
