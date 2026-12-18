// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Notation;

/// <summary>
/// Markdown 記法などに使う記号を、設定「記号の形」で全角を選んでいても打った半角にする:
/// * ` が 2 個以上 (強調 **bold**・*italic*、コード `code`・```) と、* + ` だけ (検索のワイルドカード・演算子: issue #2224、コードの開き)。
/// - だけの入力は、長音を足すとき (サーバ の後の ー) と見分けられないので半角にしない。
/// 見出しの # (## + Space) は CompositionTextState.IsMarkdownMarker が打った半角で確定する。
/// </summary>
internal static class MarkdownSymbols
{
    public static ComposedText Apply(ComposedText text, string typed) =>
        Half(Half(Half(text, typed, '*', '＊', paired: true), typed, '`', '｀', paired: true), typed, '+', '＋', paired: false);

    /// <summary>typed が c だけか (paired なら c が 2 個以上でも) なら、text の full を c にする。</summary>
    private static ComposedText Half(ComposedText text, string typed, char c, char full, bool paired) =>
        typed == c.ToString() || paired && typed.Count(t => t == c) >= 2 ? text.MapChars(chars => chars.Replace(full, c)) : text;
}
