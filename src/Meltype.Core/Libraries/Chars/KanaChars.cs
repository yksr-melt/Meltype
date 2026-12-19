// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text;

namespace Meltype.Libraries.Chars;

/// <summary>かな・カタカナ・漢字の文字種の判定と、ひらがな ⇔ カタカナ・半角カタカナへの変換。複数の場所に同じ式を書かないためにまとめた。</summary>
internal static class KanaChars
{
    private const int KatakanaOffset = 0x60;

    public static bool IsHiragana(char c) => c is >= 'ぁ' and <= 'ゖ';

    /// <summary>ひらがな、または長音符 (ー)。読みとして使える文字。</summary>
    public static bool IsHiraganaOrLongMark(char c) => c is >= 'ぁ' and <= 'ゖ' or 'ー';

    public static bool IsKatakana(char c) => c is >= 'ァ' and <= 'ヶ';

    /// <summary>ひらがな・カタカナ (ヷ〜ヺ を含む)・長音符 (ー)。</summary>
    public static bool IsKana(char c) => c is (>= 'ぁ' and <= 'ゖ') or (>= 'ァ' and <= 'ヺ') or 'ー';

    /// <summary>小書きの母音・拗音 (ぁ ゃ ゎ ァ ャ ヮ …)。直前のかなと合わせて 1 拍になる。っ は 1 拍なので含めない。</summary>
    public static bool IsSmallKana(char c) => c is 'ぁ' or 'ぃ' or 'ぅ' or 'ぇ' or 'ぉ' or 'ゃ' or 'ゅ' or 'ょ' or 'ゎ'
        or 'ァ' or 'ィ' or 'ゥ' or 'ェ' or 'ォ' or 'ャ' or 'ュ' or 'ョ' or 'ヮ';

    /// <summary>漢字・互換漢字 (﨑)・漢字と同じ位置に書く記号 (々 〆 〇)。</summary>
    public static bool IsKanji(char c) => c is >= '㐀' and <= '䶿' or >= '一' and <= '鿿' or >= '\uF900' and <= '\uFAFF' or >= '々' and <= '〇';

    /// <summary>かな・漢字。日本語の文字か (英単語の前後の空白・候補が日本語か) を、どこでもこの条件で見る。</summary>
    public static bool IsJapanese(char c) => c is >= '\u3040' and <= '\u30FF' || IsKanji(c);

    /// <summary>漢字かカタカナ。かな (助詞・送り仮名) だけでない語かを見るのに使う。</summary>
    public static bool IsKanjiOrKatakana(char c) => IsKanji(c) || IsKatakana(c);

    private const string Dakuten = "かがきぎくぐけげこごさざしじすずせぜそぞただちぢつづてでとどはばひびふぶへべほぼうゔ";
    private const string Handakuten = "はぱひぴふぷへぺほぽ";

    /// <summary>濁点・半濁点を直前のかなに付けた文字 (か + ゛ → が)。付けられなければ null。</summary>
    public static char? Combine(char previous, char mark)
    {
        var table = mark == '゛' ? Dakuten : mark == '゜' ? Handakuten : null;
        if (table is null) return null;
        var index = table.IndexOf(previous);
        return index >= 0 && index % 2 == 0 ? table[index + 1] : null;
    }

    public static string ToHiragana(string text) => new(text.Select(c => IsKatakana(c) ? (char)(c - KatakanaOffset) : c).ToArray());

    public static string ToKatakana(string text) => new(text.Select(c => IsHiragana(c) ? (char)(c + KatakanaOffset) : c).ToArray());

    /// <summary>全角カタカナを半角カタカナにする。濁点・半濁点は半角の ﾞ / ﾟ に分ける。</summary>
    public static string ToHalfWidthKatakana(string katakana)
    {
        const string full = "。「」、・ヲァィゥェォャュョッーアイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワンヵヶ";
        const string half = "｡｢｣､･ｦｧｨｩｪｫｬｭｮｯｰｱｲｳｴｵｶｷｸｹｺｻｼｽｾｿﾀﾁﾂﾃﾄﾅﾆﾇﾈﾉﾊﾋﾌﾍﾎﾏﾐﾑﾒﾓﾔﾕﾖﾗﾘﾙﾚﾛﾜﾝｶｹ";
        var builder = new StringBuilder(katakana.Length);
        foreach (var c in katakana.Normalize(NormalizationForm.FormD))
        {
            if (c is '゙' or '゛')
            {
                builder.Append('ﾞ');
                continue;
            }
            if (c is '゚' or '゜')
            {
                builder.Append('ﾟ');
                continue;
            }
            var index = full.IndexOf(c);
            builder.Append(index >= 0 ? half[index] : c);
        }
        return builder.ToString();
    }
}
