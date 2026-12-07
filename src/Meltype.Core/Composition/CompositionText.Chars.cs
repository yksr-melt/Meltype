// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text;
using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Libraries.Chars;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>記号・カタカナ・全角の文字の変換。</summary>
internal static partial class CompositionText
{
    private static string PendingText(TextReading state, TextEnv env, bool final)
    {
        var pending = CompositionText.Pending(state);
        if (pending.Length == 0) return "";
        return env.Detector.Romaji.ConvertLenient(pending.ToLowerInvariant(), final);
    }

    /// <summary>
    /// 打った英字の [start, end) に入っている、入力途中の子音の読み。
    /// 区間分けは入力途中の子音の途中でも区切る (bug|w の g は英語の区間、w は日本語の区間) ので、区間には入力途中の子音の一部だけが入ることがある (#2417)。
    /// </summary>
    private static string PendingText(TextReading state, TextEnv env, int start, int end, bool final)
    {
        var pending = CompositionText.Pending(state);
        var unitsEnd = CompositionText.Raw(state).Length - pending.Length;
        var inRange = pending[Math.Clamp(start - unitsEnd, 0, pending.Length)..Math.Clamp(end - unitsEnd, 0, pending.Length)];
        return inRange.Length == 0 ? "" : env.Detector.Romaji.ConvertLenient(inRange.ToLowerInvariant(), final);
    }

    /// <summary>最後の区間 last に入っている、入力途中の子音の読み。</summary>
    private static string PendingText(TextReading state, TextEnv env, CompositionSegment last, bool final)
    {
        var length = CompositionText.Raw(state).Length;
        return CompositionText.PendingText(state, env, length - last.Raw.Length, length, final);
    }

    /// <summary>全角の記号 (＃ （ ％ ’ ￥) を半角に戻す。かな・漢字・句読点 (、。「」ー) はそのまま。</summary>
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

    /// <summary>z + 記号 (Microsoft IME と同じ): z/ → ・、z. → …、z, → ‥、z- → ～、z[ → 『、z] → 』。zh zj zk zl → ← ↓ ↑ →。</summary>
    private static char? ZSymbol(char c) => char.ToLowerInvariant(c) switch
    {
        '/' => '・',
        '.' => '…',
        ',' => '‥',
        '-' => '～',
        '[' => '『',
        ']' => '』',
        'h' => '←',
        'j' => '↓',
        'k' => '↑',
        'l' => '→',
        _ => null,
    };

    public static string ToKatakana(string hiragana) => KanaChars.ToKatakana(hiragana);

    /// <summary>全角カタカナを半角カタカナにする。濁点・半濁点は半角の ﾞ / ﾟ に分ける。</summary>
    public static string ToHalfWidthKatakana(string katakana)
    {
        const string full = "。「」、・ヲァィゥェォャュョッーアイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワンヵヶ";
        const string half = "｡｢｣､･ｦｧｨｩｪｫｬｭｮｯｰｱｲｳｴｵｶｷｸｹｺｻｼｽｾｿﾀﾁﾂﾃﾄﾅﾆﾇﾈﾉﾊﾋﾌﾍﾎﾏﾐﾑﾒﾓﾔﾕﾖﾗﾘﾙﾚﾛﾜﾝｶｹ";
        var builder = new StringBuilder(katakana.Length);
        foreach (var c in katakana.Normalize(NormalizationForm.FormD))
        {
            if (c is '\u3099' or '゛')
            {
                builder.Append('ﾞ');
                continue;
            }
            if (c is '\u309A' or '゜')
            {
                builder.Append('ﾟ');
                continue;
            }
            var index = full.IndexOf(c);
            builder.Append(index >= 0 ? half[index] : c);
        }
        return builder.ToString();
    }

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
}
