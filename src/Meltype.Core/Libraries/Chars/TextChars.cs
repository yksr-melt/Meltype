// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using System.Text;

namespace Meltype.Libraries.Chars;

/// <summary>文字列の言語 (英語か日本語か)、半角・全角の文字の扱いと、確定してよい文字。</summary>
internal static class TextChars
{
    /// <summary>
    /// 制御文字 (C0・C1。タブ・改行・ESC など) と行・段落の区切り (U+2028・U+2029) が無いか。
    /// これらは確定すると、入力欄や端末に改行・キー操作として届く。
    /// 書式文字 (ZWJ・国旗のタグ文字など) は絵文字の一部なので許す。
    /// </summary>
    public static bool IsOneLine(string text) => !text.EnumerateRunes().Any(r =>
        Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    /// <summary>
    /// 外から来た文字列 (クリップボード・再生中の曲名・Issue のタイトル) が候補に出してよい 1 行なら、前後の空白を除いたもの。
    /// 曲名は Web ページなどが自由に決められるので、どれも同じ条件で調べる。
    /// 長さの上限は、GitHub の Issue のタイトルの上限 (256 文字) に合わせる。
    /// </summary>
    public static string? CandidateLine(string? text) =>
        text?.Trim() is { Length: > 0 and <= 256 } line && IsOneLine(line) ? line : null;

    /// <summary>文字列にかな・漢字が含まれるか。変換と学習で、選んだ候補が日本語かを同じ条件で見る。</summary>
    public static bool IsJapaneseText(string text) => text.Any(c => c is >= '぀' and <= 'ヿ' or >= '㐀' and <= '䶿' or >= '一' and <= '鿿');

    /// <summary>確定済みの文字列の最後の行の、最後の言語の分かる文字が英字なら英語、かな・漢字・全角記号なら日本語。</summary>
    public static bool? LanguageOf(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        for (var i = text.Length - 1; i >= 0; i--)
        {
            if (text[i] is '\r' or '\n') return null; // 前の行は別の文
            if (Classify(text[i]) is { } english) return english;
            if (text[i] >= 0x80 && !char.IsWhiteSpace(text[i]) && text[i] != '　') return null;
        }
        return null;
    }

    /// <summary>キャレットの後ろの文字列の最初の行の、最初の言語の分かる文字で判断する。</summary>
    public static bool? LanguageOfStart(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        foreach (var c in text)
        {
            if (c is '\r' or '\n') return null; // 次の行は別の文
            if (Classify(c) is { } english) return english;
            if (c >= 0x80 && !char.IsWhiteSpace(c) && c != '　') return null;
        }
        return null;
    }

    /// <summary>
    /// 英字なら英語 (true)、かな・漢字・全角文字・日本語の文で使う記号 (○ ※ ★ 「」 など U+2000 以降) なら日本語 (false)、
    /// 空白・数字・英文の記号なら判断しない (null)。数字は日本語の文でも半角で打つ (今日は100、)。
    /// </summary>
    private static bool? Classify(char c)
    {
        if (char.IsAsciiLetter(c)) return true;
        if (c >= '\u2000' && !char.IsWhiteSpace(c) && c != '\u3000') return false;
        return null;
    }

    /// <summary>
    /// 変換エンジンは読みの中の英数字を全角にする (2025ねん → ２０２５年、sだけが → ｓだけが) ので、
    /// 半角で打った数字・英字は半角に戻す。読みに半角の英数字が無ければ (全角を選んだ候補など) そのまま。
    /// </summary>
    public static string NormalizeHalfWidth(string converted, string reading)
    {
        var digits = reading.Any(char.IsAsciiDigit);
        var letters = reading.Any(char.IsAsciiLetter);
        if (!digits && !letters) return converted;
        var chars = converted.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (digits && chars[i] is >= '０' and <= '９') chars[i] = (char)(chars[i] - 0xFEE0);
            else if (letters && chars[i] is >= 'Ａ' and <= 'Ｚ' or >= 'ａ' and <= 'ｚ') chars[i] = (char)(chars[i] - 0xFEE0);
        }
        return new string(chars);
    }

    /// <summary>半角の英数字・記号 (! 〜 ~) と空白を全角にする。</summary>
    public static string ToFullWidth(string text)
    {
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is >= '!' and <= '~') chars[i] = (char)(chars[i] + 0xFEE0);
            else if (chars[i] == ' ') chars[i] = '　';
        }
        return new string(chars);
    }

    /// <summary>全角の英数字・記号 (！〜～) と全角の空白を半角にする。</summary>
    public static string ToHalfWidth(string text) =>
        new(text.Select(c => c is >= '！' and <= '～' ? (char)(c - 0xFEE0) : c == '　' ? ' ' : c).ToArray());

    /// <summary>全角の記号 (＃ （ ％ ’ ￥) を半角に戻す。かな・漢字・句読点 (、。「」ー) と全角の英数字はそのまま。</summary>
    public static string SymbolsToHalfWidth(string text)
    {
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = chars[i] switch
            {
                '’' => '\'',
                '”' => '"',
                '￥' => '¥',
                >= '！' and <= '～' when !char.IsLetterOrDigit(chars[i]) => (char)(chars[i] - 0xFEE0),
                _ => chars[i],
            };
        }
        return new string(chars);
    }
}
