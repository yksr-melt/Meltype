// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Detection;

namespace Meltype.Ime;

/// <summary>
/// 設定アプリのユーザー辞書の登録で打った読みを、ひらがなにする。読みはローマ字で打ってもよい (kigoutou → きごうとう)。
/// ユーザーのローマ字の表 (dataDirectory/dictionaries/romaji.txt) も使う。
/// </summary>
public sealed class TypedReading(string dataDirectory)
{
    private readonly RomajiDetector _romaji = RomajiDetector.CreateDefault(Path.Combine(dataDirectory, "dictionaries"));

    public string ToHiragana(string input)
    {
        var text = input.Trim();
        if (!text.Any(char.IsAsciiLetter)) return text;
        var lower = text.ToLowerInvariant();
        var kana = _romaji.ConvertLenient(lower, final: true);
        // 全体がかなにならなければ、打った半角のまま読みにする (ast・;ty)。変換は打った半角全体を小文字にして読みとして引く (Sentences.HasRegisteredReading)
        return kana.Any(c => c is > ' ' and <= '~' && !char.IsAsciiDigit(c)) ? lower : kana;
    }
}
