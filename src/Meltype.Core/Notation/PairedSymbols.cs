// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 aster-void

namespace Meltype.Notation;

/// <summary>設定の記号の幅。</summary>
/// <param name="FullWidthParentheses">設定「カッコを全角で入力」: ( ) を、英語のそばでも全角にする。</param>
/// <param name="SquareBrackets">設定「[ ] を［］にする」: [ ] を「」でなく［］にする。</param>
internal readonly record struct SymbolStyle(bool FullWidthParentheses, bool SquareBrackets);

/// <summary>
/// 日本語の区間に打った、対になる記号 ([ ] ( ) { } ' ") の幅 (<see cref="SpanKind.Symbol"/> の区間)。日本語の中では全角
/// ([ ] は「」か［］、( ) は設定「カッコを全角で入力」のときだけ全角)。
/// 開きと閉じの記号は同じ幅にする。すぐ後ろが英語 ((Ooh) か、開きか閉じの記号の片方が半角 ("…Go Through!"・printf("にほんご")) なら、両方を半角にする。
/// 閉じの記号が英語の語のすぐ後ろ (間の記号 ! . は飛ばす: …Through!") なら、閉じも、間の記号も半角にする。
/// まだ閉じていない開きの記号の後ろに英語の語がある ("打ち上げ話はGo) も、英語の文を続けて打っているので半角にする。
/// </summary>
internal static class PairedSymbols
{
    /// <summary>c が、幅をこの規則で決める打った記号か。</summary>
    public static bool Is(char c) => c is '[' or ']' or '(' or ')' or '{' or '}' or '\'' or '"';

    /// <summary>開きの記号と、その閉じの記号 ([ ] は日本語の入力では「」なので、英語の前後でも半角にしない)。</summary>
    private static readonly Dictionary<char, char> Openers = new() { ['('] = ')', ['{'] = '}', ['"'] = '"', ['\''] = '\'' };

    /// <summary>日本語の中で打った記号 c の文字。</summary>
    public static char Japanese(char c, SymbolStyle style) => c switch
    {
        '[' => style.SquareBrackets ? '［' : '「',
        ']' => style.SquareBrackets ? '］' : '」',
        // ASCII の括弧はチャット本文でもそのまま使われるため、入力した幅を保つ。
        '(' => style.FullWidthParentheses ? '（' : '(',
        ')' => style.FullWidthParentheses ? '）' : ')',
        '{' => '｛',
        '}' => '｝',
        '\'' => '’',
        '"' => '”',
        _ => throw new ArgumentOutOfRangeException(nameof(c), c, "対になる記号でない"),
    };

    /// <summary>typed は打った文字 (かな入力では空。打った記号の幅は日本語の中のまま)。</summary>
    public static ComposedText Apply(ComposedText text, string typed, SymbolStyle style)
    {
        if (!text.Spans.Any(s => s.Kind == SpanKind.Symbol)) return text;
        var chars = new List<(char C, SpanKind Kind)>();
        foreach (var span in text.Spans) foreach (var c in span.Text) chars.Add((c, span.Kind));
        var half = new bool[chars.Count];
        if (typed.Length > 0) HalfWidth(chars, half, style);
        var result = new List<ComposedText>();
        for (var i = 0; i < chars.Count; i++)
        {
            var (c, kind) = chars[i];
            result.Add(kind switch
            {
                SpanKind.Symbol when half[i] => ComposedText.English(c.ToString()),
                SpanKind.Symbol => ComposedText.Of(SpanKind.Japanese, Japanese(c, style).ToString()),
                // 半角にした記号の間の句読点 ("Go Through, ok") は、打った , . のまま。ほかの記号 (Go！) も打った半角にする
                SpanKind.Punctuation when half[i] => ComposedText.English(c == '、' ? "," : "."),
                SpanKind.Japanese when half[i] => ComposedText.English(((char)(c - 0xFEE0)).ToString()),
                _ => ComposedText.Of(kind, c.ToString()),
            });
        }
        return Merge(ComposedText.Concat(result));
    }

    private static void HalfWidth(List<(char C, SpanKind Kind)> chars, bool[] half, SymbolStyle style)
    {
        bool English(int i) => i >= 0 && i < chars.Count && chars[i].Kind is SpanKind.English or SpanKind.Typed or SpanKind.Protected;
        bool EnglishLetter(int i) => English(i) && char.IsAsciiLetter(chars[i].C);
        // すでに半角の記号 (英語の区間の記号・日本語の中でも半角の ( ))
        bool IsHalf(int i) => chars[i].Kind != SpanKind.Symbol || Japanese(chars[i].C, style) == chars[i].C;
        // 間の記号。日本語の中で打った記号 (Go! の ！) は全角で、句読点は 、。 になっている
        bool IsTypedSymbol(int i) => chars[i].Kind == SpanKind.Punctuation || chars[i].C is >= '!' and <= '~' or >= '！' and <= '～' && !char.IsLetterOrDigit(chars[i].C);
        foreach (var (open, close) in Pairs(chars))
        {
            // 設定「カッコを全角で入力」: 英語のそばでも全角のまま
            if (style.FullWidthParentheses && chars[open].C == '(') continue;
            var afterEnglish = -1;
            if (close > open)
            {
                var k = close - 1;
                while (k > open && IsTypedSymbol(k)) k--;
                if (k > open && EnglishLetter(k)) afterEnglish = k;
            }
            var unclosedBeforeEnglish = close < 0 && Enumerable.Range(open + 1, chars.Count - open - 1).Any(EnglishLetter);
            // 開きと閉じは同じ幅にする (片方が英語の区間の半角なら、もう片方も半角: printf("にほんご")・{a{にほん}b})
            if (!IsHalf(open) && !EnglishLetter(open + 1) && !(close >= 0 && IsHalf(close)) && afterEnglish < 0 && !unclosedBeforeEnglish) continue;
            half[open] = true;
            if (close >= 0) half[close] = true;
            for (var k = afterEnglish + 1; afterEnglish >= 0 && k < close; k++) half[k] = chars[k].Kind != SpanKind.Japanese || chars[k].C is >= '！' and <= '～';
        }
    }

    /// <summary>
    /// 開きの記号と、対になる閉じの記号の位置 (閉じていなければ -1)。括弧は入れ子を数え ({a{にほん}b} の外側の { は外側の })、
    /// 引用符 (開きと閉じが同じ記号) は次の同じ記号と組にする。
    /// </summary>
    private static IEnumerable<(int Open, int Close)> Pairs(List<(char C, SpanKind Kind)> chars)
    {
        var used = new bool[chars.Count];
        for (var i = 0; i < chars.Count; i++)
        {
            if (used[i] || !Openers.TryGetValue(chars[i].C, out var closer)) continue;
            var close = -1;
            for (int k = i + 1, depth = 0; k < chars.Count; k++)
            {
                if (closer != chars[i].C && chars[k].C == chars[i].C) depth++;
                else if (chars[k].C == closer && depth-- == 0)
                {
                    close = k;
                    break;
                }
            }
            if (close >= 0) used[close] = true;
            if (chars[i].Kind == SpanKind.Symbol || close >= 0 && chars[close].Kind == SpanKind.Symbol) yield return (i, close);
        }
    }

    /// <summary>隣り合う同じ種類の区間をつなぐ。</summary>
    private static ComposedText Merge(ComposedText text)
    {
        var spans = new List<TextSpan>();
        foreach (var span in text.Spans)
        {
            if (spans.Count > 0 && spans[^1].Kind == span.Kind && span.Kind is SpanKind.Japanese or SpanKind.English) spans[^1] = spans[^1] with { Text = spans[^1].Text + span.Text };
            else spans.Add(span);
        }
        return ComposedText.Concat(spans.Select(s => ComposedText.Of(s.Kind, s.Text)));
    }
}
