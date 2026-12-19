// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Collections.Frozen;

namespace Meltype.Notation;

/// <summary>
/// 日本語の区間に打った記号 (<see cref="SpanKind.Symbol"/> の区間) の形を決める。記号 1 つずつの形は <see cref="SymbolForms.Japanese"/>。
/// / は、かな・漢字のすぐ後ろだけ日本語の中の形にする (いろん/ますく → いろん・ますく: issue #502)。英字・数字の後ろ (and/or、3/4、URL) と入力の始め (/help) は / のまま (issue #122)。
/// 対になる記号 ([ ] ( ) { } ' ") は並び全体で幅を決める。設定「記号の形」で形を決めた記号は、英語のそばでもその形にする。ここから下は、Meltype が決める記号の規則。
/// 開きと閉じの記号は同じ幅にする。すぐ後ろが英語 ((Ooh) か、開きか閉じの記号の片方が半角 ("…Go Through!"・printf("にほんご")) なら、両方を半角にする。
/// 閉じの記号が英語の語のすぐ後ろ (間の記号 ! . は飛ばす: …Through!") なら、閉じも、間の記号も半角にする。
/// まだ閉じていない開きの記号の後ろに英語の語がある ("打ち上げ話はGo) も、英語の文を続けて打っているので半角にする。
/// </summary>
internal static class TypedSymbols
{
    /// <summary>c が、幅をこの規則で決める打った記号か。</summary>
    public static bool Is(char c) => c is '[' or ']' or '(' or ')' or '{' or '}' or '\'' or '"';

    /// <summary>開きの記号と、その閉じの記号 ([ ] は日本語の入力では「」なので、英語の前後でも半角にしない)。</summary>
    private static readonly FrozenDictionary<char, char> Openers = new Dictionary<char, char>() { ['('] = ')', ['{'] = '}', ['"'] = '"', ['\''] = '\'' }.ToFrozenDictionary();

    /// <summary>組にする記号 (幅をそろえないが、変換で選び直すときに対の相手を同じ形にする [ ] も含める)。</summary>
    private static readonly FrozenDictionary<char, char> AllOpeners = new Dictionary<char, char>(Openers) { ['['] = ']' }.ToFrozenDictionary();

    /// <summary>
    /// typed は打った文字 (かな入力では空。打った記号の幅は日本語の中のまま)。openQuotes は入力の前で開いたままの引用符。
    /// 組の片方が決まった形 (英語の区間の半角・変換で選び直した ＂ “ など) なら、もう片方の打った記号も同じ形にする。
    /// </summary>
    public static ComposedText Apply(ComposedText text, string typed, SymbolStyle style, OpenQuotes openQuotes)
    {
        if (!text.Spans.Any(s => s.Kind == SpanKind.Symbol)) return text;
        var chars = new List<(char C, SpanKind Kind)>();
        foreach (var span in text.Spans) foreach (var c in span.Text) chars.Add((c, span.Kind));
        var forms = new char?[chars.Count];
        var half = new bool[chars.Count];
        var marks = Marks(chars);
        var closing = Closing(marks, openQuotes);
        if (typed.Length > 0) Decide(chars, marks, forms, half, style);
        var result = new List<ComposedText>();
        for (var i = 0; i < chars.Count; i++)
        {
            var (c, kind) = chars[i];
            result.Add(kind switch
            {
                SpanKind.Symbol when forms[i] is { } form => ComposedText.Of(form < 0x80 ? SpanKind.English : SpanKind.Japanese, form.ToString()),
                SpanKind.Symbol when half[i] || c == '/' && !(i > 0 && chars[i - 1] is { Kind: SpanKind.Japanese, C: >= '\u3000' }) => ComposedText.English(c.ToString()),
                SpanKind.Symbol => ComposedText.Of(SpanKind.Japanese, SymbolForms.Japanese(c, style, closing[i]).ToString()),
                // 半角にした記号の間の句読点 ("Go Through, ok") は、打った , . のまま。ほかの記号 (Go！) も打った半角にする
                SpanKind.Punctuation when half[i] => ComposedText.English(c == '、' ? "," : "."),
                SpanKind.Japanese when half[i] => ComposedText.English(((char)(c - 0xFEE0)).ToString()),
                _ => ComposedText.Of(kind, c.ToString()),
            });
        }
        return Merge(ComposedText.Concat(result));
    }

    /// <summary>
    /// 文字ごとの打った記号 (記号でなければ \0)。英字に挟まれた ' (it's・don't) はアポストロフィなので記号にしない (引用符の組に数えない)。
    /// </summary>
    private static List<char> Marks(List<(char C, SpanKind Kind)> chars) =>
        chars.Select((c, i) => c.C == '\'' && i > 0 && i < chars.Count - 1 && char.IsAsciiLetter(chars[i - 1].C) && char.IsAsciiLetter(chars[i + 1].C) ? '\0'
            : c.Kind == SpanKind.Symbol ? c.C : TypedOf(c.C)).ToList();

    /// <summary>
    /// 文字ごとの、引用符を閉じる位置か。同じ引用符は開きと閉じを交互にする (<see cref="Pairs"/> と同じ組)。入力の前で開いたままの引用符は、最初を閉じにする。
    /// </summary>
    private static bool[] Closing(List<char> marks, OpenQuotes openQuotes)
    {
        var closing = new bool[marks.Count];
        foreach (var quote in (ReadOnlySpan<char>)['"', '\''])
        {
            var close = openQuotes.Has(quote);
            for (var i = 0; i < marks.Count; i++)
            {
                if (marks[i] != quote) continue;
                closing[i] = close;
                close = !close;
            }
        }
        return closing;
    }

    private static void Decide(List<(char C, SpanKind Kind)> chars, List<char> typed, char?[] forms, bool[] half, SymbolStyle style)
    {
        foreach (var (open, close) in Pairs(typed))
        {
            if (MatchPartner(chars, forms, open, close)) continue;
            if (chars[open].Kind != SpanKind.Symbol && (close < 0 || chars[close].Kind != SpanKind.Symbol)) continue;
            // Wiki リンクは二重の開きだけでも半角にする (Obsidian の補完は [[ で始まる)。
            // 普通の角括弧はリンク先の ( を打つまで日本語のままにする。
            if (typed[open] == '[' && (open > 0 && typed[open - 1] == '[' || open + 1 < typed.Count && typed[open + 1] == '[' ||
                close >= 0 && close + 1 < typed.Count && typed[close + 1] == '('))
            {
                half[open] = true;
                if (close >= 0) half[close] = true;
                if (open > 0 && chars[open - 1] is ('!', SpanKind.Symbol)) half[open - 1] = true;
                continue;
            }
            if (typed[open] == '(' && open > 0 && typed[open - 1] == ']' && half[open - 1])
            {
                half[open] = true;
                if (close >= 0) half[close] = true;
                continue;
            }
            // [ ] は日本語の入力では「」なので、英語の前後でも半角にしない
            if (!Openers.ContainsKey(typed[open])) continue;
            // 設定「記号の形」で形を決めた記号は、英語のそばでもその形のまま
            if (style.IsFixed(typed[open])) continue;
            DecideWidth(chars, half, style, open, close);
        }
        // 設定「記号の形」で形を決めた記号も、語の頭の英語の前なら半角にする (!git・*excel は全角だと記法にならない)
        HalfWidthWordPrefixes(chars, half);
    }

    /// <summary>
    /// 語の頭 (入力の始めか空白の後ろ) に打った * + ! は、続けて打った同じ記号ごと、すぐ後ろが英語なら半角にする
    /// (検索の *excel・+excel: issue #2224。シェルのコマンドを実行する Claude Code・Jupyter の !git)。
    /// </summary>
    private static void HalfWidthWordPrefixes(List<(char C, SpanKind Kind)> chars, bool[] half)
    {
        for (var i = 0; i < chars.Count; i++)
        {
            if (chars[i] is not { Kind: SpanKind.Symbol, C: '*' or '+' or '!' } || i > 0 && chars[i - 1].C != ' ') continue;
            var next = i + 1;
            while (next < chars.Count && chars[next] == chars[i]) next++;
            if (next < chars.Count && chars[next].Kind is SpanKind.English or SpanKind.Protected && char.IsAsciiLetter(chars[next].C))
                Array.Fill(half, true, i, next - i);
            i = next - 1;
        }
    }

    /// <summary>
    /// 打った記号でない方 (選び直した形・変換エンジンの答えの 「) が日本語の形なら、打った記号の方をその形に合わせて true。
    /// 英語の区間の半角の記号は、幅の決まり (<see cref="DecideWidth"/>) で合わせる。
    /// </summary>
    private static bool MatchPartner(List<(char C, SpanKind Kind)> chars, char?[] forms, int open, int close)
    {
        if (close < 0 || (chars[open].Kind == SpanKind.Symbol) == (chars[close].Kind == SpanKind.Symbol)) return false;
        var (symbol, other) = chars[open].Kind == SpanKind.Symbol ? (open, close) : (close, open);
        if (chars[other].Kind != SpanKind.Japanese) return false;
        forms[symbol] = Partner(chars[other].C, symbol == close);
        return true;
    }

    /// <summary>
    /// 開きと閉じは同じ幅にする (片方が英語の区間の半角なら、もう片方も半角: printf("にほんご")・{a{にほん}b})。
    /// 中が空の組のすぐ後ろが英語 (''Go) も、英語を囲む記号として半角にする。
    /// </summary>
    private static void DecideWidth(List<(char C, SpanKind Kind)> chars, bool[] half, SymbolStyle style, int open, int close)
    {
        var afterEnglish = EnglishBeforeClose(chars, open, close);
        var unclosedBeforeEnglish = close < 0 && Enumerable.Range(open + 1, chars.Count - open - 1).Any(i => IsEnglishLetter(chars, i));
        var emptyBeforeEnglish = close == open + 1 && IsEnglishLetter(chars, close + 1);
        if (!IsHalf(chars, style, open) && !IsEnglishLetter(chars, open + 1) && !(close >= 0 && IsHalf(chars, style, close)) && afterEnglish < 0 && !unclosedBeforeEnglish && !emptyBeforeEnglish) return;
        half[open] = true;
        if (close >= 0) half[close] = true;
        for (var k = afterEnglish + 1; afterEnglish >= 0 && k < close; k++) half[k] = chars[k].Kind != SpanKind.Japanese || chars[k].C is >= '！' and <= '～';
    }

    /// <summary>閉じの記号の前の、間の記号 (Go! の ！) を飛ばした所が英字なら、その位置。無ければ -1。</summary>
    private static int EnglishBeforeClose(List<(char C, SpanKind Kind)> chars, int open, int close)
    {
        if (close <= open) return -1;
        var k = close - 1;
        while (k > open && IsTypedSymbol(chars, k)) k--;
        return k > open && IsEnglishLetter(chars, k) ? k : -1;
    }

    private static bool IsEnglishLetter(List<(char C, SpanKind Kind)> chars, int i) =>
        i >= 0 && i < chars.Count && chars[i].Kind is SpanKind.English or SpanKind.Protected && char.IsAsciiLetter(chars[i].C);

    // すでに半角の記号 (英語の区間の記号・日本語の中でも半角の ( ))
    private static bool IsHalf(List<(char C, SpanKind Kind)> chars, SymbolStyle style, int i) =>
        chars[i].Kind == SpanKind.Symbol ? SymbolForms.Japanese(chars[i].C, style, closing: false) == chars[i].C : chars[i].C < 0x80;

    // 間の記号。日本語の中で打った記号 (Go! の ！) は全角で、句読点は 、。 になっている
    private static bool IsTypedSymbol(List<(char C, SpanKind Kind)> chars, int i) =>
        chars[i].Kind == SpanKind.Punctuation || chars[i].C is >= '!' and <= '~' or >= '！' and <= '～' && !char.IsLetterOrDigit(chars[i].C);

    /// <summary>
    /// 開きの記号と、対になる閉じの記号の位置 (閉じていなければ -1)。typed は文字ごとの打った記号 (記号でなければ \0)。
    /// 括弧は入れ子を数え ({a{にほん}b} の外側の { は外側の })、引用符 (開きと閉じが同じ記号) は次の同じ記号と組にする。
    /// </summary>
    private static IEnumerable<(int Open, int Close)> Pairs(List<char> typed)
    {
        var used = new bool[typed.Count];
        for (var i = 0; i < typed.Count; i++)
        {
            if (used[i] || !AllOpeners.TryGetValue(typed[i], out var closer)) continue;
            var close = -1;
            for (int k = i + 1, depth = 0; k < typed.Count; k++)
            {
                if (closer != typed[i] && typed[k] == typed[i]) depth++;
                else if (typed[k] == closer && depth-- == 0)
                {
                    close = k;
                    break;
                }
            }
            if (close >= 0) used[close] = true;
            yield return (i, close);
        }
    }

    /// <summary>形の決まった文字 c を打った記号に読み替えたもの (”・＂・「 → " [)。日本語の中の ￥ は打った \ (エスケープ)。記号でなければ \0。</summary>
    private static char TypedOf(char c) => c switch
    {
        _ when Is(c) => c,
        >= '！' and <= '～' when Is((char)(c - 0xFEE0)) => (char)(c - 0xFEE0),
        '￥' => '\\',
        _ => JapanesePairs.FirstOrDefault(p => p.Open == c || p.Close == c).Typed,
    };

    /// <summary>日本語の中の形の、開きと閉じの組と、その組の打った記号。</summary>
    private static readonly ImmutableArray<(char Open, char Close, char Typed)> JapanesePairs =
    [
        ('「', '」', '['), ('｢', '｣', '['), ('［', '］', '['), ('（', '）', '('), ('｛', '｝', '{'), ('”', '”', '"'), ('“', '”', '"'), ('〝', '〟', '"'), ('’', '’', '\''), ('‘', '’', '\''),
    ];

    /// <summary>組の片方の形 c に合わせた、もう片方の形 (close なら閉じの形)。合わせる形が無ければ null (打った記号の既定の形にする)。</summary>
    private static char? Partner(char c, bool close)
    {
        if (Is(c)) return close ? Closer(c) : Opener(c);
        if (c is >= '！' and <= '～') return TypedOf(c) is var t && t != '\0' ? (char)((close ? Closer(t) : Opener(t)) + 0xFEE0) : null;
        foreach (var (open, closeChar, _) in JapanesePairs)
            if (c == open || c == closeChar) return close ? closeChar : open;
        return null;
    }

    private static char Closer(char c) => AllOpeners.TryGetValue(c, out var closer) ? closer : c;

    private static char Opener(char c) => AllOpeners.FirstOrDefault(p => p.Value == c, new(c, c)).Key;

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
