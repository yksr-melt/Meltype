// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Libraries.Chars;

/// <summary>
/// メンション (Discord・X の @kuraido) の文字。保護区間・記号の入った語・ラティスのユーザー名は、語の頭の @ をこの定義でそろえて見分ける。
/// </summary>
internal static class MentionChars
{
    /// <summary>メンションの名前に使う文字 (英数字・_ ・-)。</summary>
    public static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '-';

    /// <summary>
    /// 直前の文字 before (無ければ null) の後ろの @ が語の頭 (メンションの始まり) か。
    /// 名前の文字の後ろの @ (taro@example.com) はメールアドレスの @。空白・括弧などの後ろ ((@tanakasan) は語の頭。
    /// </summary>
    public static bool StartsAfter(char? before) => before is not { } c || !IsNameChar(c);
}
