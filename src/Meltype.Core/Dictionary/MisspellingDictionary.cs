// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using System.Text;
using Meltype.Libraries.Chars;
using Meltype.Libraries.Lexicon;

namespace Meltype.Dictionary;

/// <summary>読みの中に見つけた書き間違い。Start と Length は読み (カタカナ) の中の位置。</summary>
internal readonly record struct Misspelling(int Start, int Length, string Wrong, string Right);

/// <summary>
/// よくある書き間違い (ブレスレッド → ブレスレット、シュミレーション → シミュレーション) の辞書。「もしかして」に使う。
/// misspellings.txt の 1 行は「誤り[Tab]正しい形」か、「正しい形」だけ。どちらも読み (カタカナ・ひらがな) で書く。
/// 正しい形だけの行 (と、誤りの行の正しい形) は、濁点・半濁点・促音 (ッ)・長音 (ー)・小書き文字だけが違う
/// 綴り (ブレスレッド、ブレースレット) を見つけるのにも使う。偶然の一致を避けるため 5 文字以上の語だけ。
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "日本語入力の辞書を表す既存の公開名。コレクション型を表すものではない。")]
internal sealed class MisspellingDictionary
{
    private const int FuzzyMinimumLength = 5;
    private readonly Dictionary<string, string> _wrong = new(StringComparer.Ordinal);
    private readonly HashSet<string> _right = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _rightByShape = new(StringComparer.Ordinal);
    private int _maxRightLength;

    public int Count => _wrong.Count + _right.Count;

    public static MisspellingDictionary Load(string? userDirectory)
    {
        var dictionary = new MisspellingDictionary();
        dictionary.AddText(Libraries.Lexicon.DictionarySource.ReadEmbedded("misspellings.txt"));
        Config.DataFile.LoadUserText(userDirectory, "misspellings.txt", "ユーザーの書き間違い辞書", dictionary.AddText);
        return dictionary;
    }

    public void AddText(string text)
    {
        foreach (var line in Libraries.Lexicon.DictionarySource.LinesWithoutComments(text))
        {
            var parts = line.Split('\t', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 1) AddRight(KanaChars.ToKatakana(parts[0]));
            else if (parts.Length >= 2) Add(KanaChars.ToKatakana(parts[0]), KanaChars.ToKatakana(parts[1]));
        }
    }

    public void Add(string wrong, string right)
    {
        if (wrong.Length == 0 || right.Length == 0 || wrong == right) return;
        _wrong[wrong] = right;
        AddRight(right);
    }

    private void AddRight(string right)
    {
        if (right.Length == 0 || !_right.Add(right)) return;
        if (right.Length > _maxRightLength) _maxRightLength = right.Length;
        if (right.Length < FuzzyMinimumLength) return;
        var shape = Shape(right);
        if (!_rightByShape.TryGetValue(shape, out var list)) _rightByShape[shape] = list = [];
        list.Add(right);
    }

    /// <summary>読み (ひらがな・カタカナ) の中から書き間違いを 1 つ探す。無ければ null。</summary>
    internal Misspelling? Find(string reading)
    {
        var text = KanaChars.ToKatakana(reading);
        // 1. 辞書に書いてある誤り (長いものを優先)
        Misspelling? best = null;
        foreach (var (wrong, right) in _wrong)
        {
            var index = text.IndexOf(wrong, StringComparison.Ordinal);
            if (index < 0 || best is { } b && b.Length >= wrong.Length) continue;
            // 正しい形の一部として出てきただけ (シミュレーション の中の …) なら誤りではない。
            if (IsInsideRight(text, index, wrong.Length)) continue;
            best = new Misspelling(index, wrong.Length, wrong, right);
        }
        if (best is not null) return best;

        // 2. 濁点・促音・長音・小書き文字だけが違う綴り
        if (text.Length < FuzzyMinimumLength - 1 || _rightByShape.Count == 0) return null;
        // text 全体の Shape と各文字位置の対応表を 1 回だけ作り、部分文字列ごとの Substring・Normalize を避ける
        var shapeChars = new char[text.Length * 2];
        var shapeOffsets = new int[text.Length + 1];
        var shapeLength = BuildShapeMap(text, ref shapeChars, shapeOffsets);
        var shapeAll = shapeChars.AsSpan(0, shapeLength);
        var rightLookup = _right.GetAlternateLookup<ReadOnlySpan<char>>();
        var shapeLookup = _rightByShape.GetAlternateLookup<ReadOnlySpan<char>>();

        for (var start = 0; start < text.Length; start++)
        {
            var startOffset = shapeOffsets[start];
            for (var length = Math.Min(text.Length - start, 20); length >= FuzzyMinimumLength - 1; length--)
            {
                var part = text.AsSpan(start, length);
                if (rightLookup.Contains(part)) break; // 正しく打てている
                var partShape = shapeAll[startOffset..shapeOffsets[start + length]];
                if (!shapeLookup.TryGetValue(partShape, out var candidates)) continue;
                var right = candidates[0];
                if (IsInsideRight(text, start, length)) continue;
                return new Misspelling(start, length, text.Substring(start, length), right);
            }
        }
        return null;
    }

    private bool IsInsideRight(string text, int start, int length)
    {
        if (_right.Count == 0 || length >= _maxRightLength) return false;
        var lookup = _right.GetAlternateLookup<ReadOnlySpan<char>>();
        var maxLen = Math.Min(_maxRightLength, text.Length);
        for (var rightLen = length + 1; rightLen <= maxLen; rightLen++)
        {
            var fromMin = Math.Max(0, start + length - rightLen);
            var fromMax = Math.Min(start, text.Length - rightLen);
            for (var from = fromMin; from <= fromMax; from++)
            {
                if (lookup.Contains(text.AsSpan(from, rightLen))) return true;
            }
        }
        return false;
    }

    /// <summary>濁点・半濁点・促音・長音・小書き文字の違いを無視した形 (ブレスレッド と ブレスレット は同じ)。</summary>
    internal static string Shape(string katakana)
    {
        var buffer = katakana.Length <= 64 ? stackalloc char[katakana.Length] : new char[katakana.Length];
        var len = 0;
        for (var i = 0; i < katakana.Length; i++)
        {
            var c = katakana[i];
            if (TryNormalizeShapeChar(c, out var normalized))
            {
                if (normalized != '\0') buffer[len++] = normalized;
                continue;
            }
            return ShapeFallback(katakana);
        }
        return new string(buffer[..len]);
    }

    private static int BuildShapeMap(string text, ref char[] buffer, int[] offsets)
    {
        var pos = 0;
        offsets[0] = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (TryNormalizeShapeChar(c, out var normalized))
            {
                if (normalized != '\0')
                {
                    if (pos == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
                    buffer[pos++] = normalized;
                }
            }
            else
            {
                var decomposed = c.ToString().Normalize(NormalizationForm.FormD);
                foreach (var dc in decomposed)
                {
                    if (dc is 'ッ' or 'ー' || CharUnicodeInfo.GetUnicodeCategory(dc) == UnicodeCategory.NonSpacingMark) continue;
                    var mapped = MapSmallKatakana(dc);
                    if (pos == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
                    buffer[pos++] = mapped;
                }
            }
            offsets[i + 1] = pos;
        }
        return pos;
    }

    /// <summary>
    /// カタカナと通常の文字を FormD なしで正規化する。スキップ文字は '\0' を返す。
    /// カタカナ以外の非 ASCII 文字など Unicode 分解が必要な文字だけ false を返して FormD に委ねる。
    /// </summary>
    private static bool TryNormalizeShapeChar(char c, out char normalized)
    {
        if (c < 0x80)
        {
            normalized = c;
            return true;
        }
        if (c is 'ッ' or 'ー' or '\u3099' or '\u309A')
        {
            normalized = '\0';
            return true;
        }
        if (c is >= '\u30A0' and <= '\u30FF')
        {
            normalized = c switch
            {
                'ァ' => 'ア',
                'ィ' => 'イ',
                'ゥ' => 'ウ',
                'ェ' => 'エ',
                'ォ' => 'オ',
                'ャ' => 'ヤ',
                'ュ' => 'ユ',
                'ョ' => 'ヨ',
                'ヮ' => 'ワ',
                'ガ' => 'カ',
                'ギ' => 'キ',
                'グ' => 'ク',
                'ゲ' => 'ケ',
                'ゴ' => 'コ',
                'ザ' => 'サ',
                'ジ' => 'シ',
                'ズ' => 'ス',
                'ゼ' => 'セ',
                'ゾ' => 'ソ',
                'ダ' => 'タ',
                'ヂ' => 'チ',
                'ヅ' => 'ツ',
                'デ' => 'テ',
                'ド' => 'ト',
                'バ' or 'パ' => 'ハ',
                'ビ' or 'ピ' => 'ヒ',
                'ブ' or 'プ' => 'フ',
                'ベ' or 'ペ' => 'ヘ',
                'ボ' or 'ポ' => 'ホ',
                'ヴ' => 'ウ',
                'ヷ' => 'ワ',
                'ヸ' => 'ヰ',
                'ヹ' => 'ヱ',
                'ヺ' => 'ヲ',
                _ => c,
            };
            return true;
        }
        normalized = default;
        return false;
    }

    private static char MapSmallKatakana(char c) => c switch
    {
        'ァ' => 'ア',
        'ィ' => 'イ',
        'ゥ' => 'ウ',
        'ェ' => 'エ',
        'ォ' => 'オ',
        'ャ' => 'ヤ',
        'ュ' => 'ユ',
        'ョ' => 'ヨ',
        'ヮ' => 'ワ',
        _ => c,
    };

    private static string ShapeFallback(string katakana)
    {
        var builder = new StringBuilder(katakana.Length);
        foreach (var c in katakana.Normalize(NormalizationForm.FormD))
        {
            if (c is 'ッ' or 'ー' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(MapSmallKatakana(c));
        }
        return builder.ToString();
    }
}
