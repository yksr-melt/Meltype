// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Notation;

/// <summary>
/// 表示の ＊ ＋ を、打った半角の * + にする: * が 2 個以上 (強調 **bold**・*italic*) と、* か + だけ (検索のワイルドカード・演算子: issue #2224)。
/// - だけの入力は、長音を足すとき (サーバ の後の ー) と見分けられないので半角にしない。
/// </summary>
internal static class HalfWidthStars
{
    public static ComposedText Apply(ComposedText text, string typed) =>
        typed == "+" ? text.MapChars(chars => chars.Replace('＋', '+'))
        : typed == "*" || typed.Count(c => c == '*') >= 2 ? text.MapChars(chars => chars.Replace('＊', '*')) : text;
}
