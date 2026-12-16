// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Meltype.Libraries.Chars;

namespace Meltype.Conversion.Utility;

/// <summary>
/// 打った英字の周波数と音名を相互に変換する (440hz → A4、C6 → 1046.50Hz)。A4 = 440Hz の十二平均律で、周波数は最も近い音名にする。
/// 音名は MIDI のノート番号の範囲 (C-1〜G9) だけにする。
/// </summary>
internal sealed partial class PitchConversion : IUtilityConversion
{
    // 周波数は小数 3 桁まで、音名の変化記号は # ♯ b ♭。大文字小文字は区別しない (440HZ・c#4)
    [GeneratedRegex("^(?<f>[0-9]{1,5}(?:\\.[0-9]{1,3})?)hz$", RegexOptions.IgnoreCase)]
    private static partial Regex Frequency();

    [GeneratedRegex("^(?<n>[a-g])(?<a>[#♯b♭]?)(?<o>-?[0-9])$", RegexOptions.IgnoreCase)]
    private static partial Regex NoteName();

    private static readonly ImmutableArray<string> Names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    public UtilityCandidates? Convert(UtilityInput input) =>
        input.Text.KanaInput ? null : Candidate(input.Text.Raw) is { } candidate ? new([candidate], UtilityPlacement.Append) { Learnable = true } : null;

    /// <summary>周波数か音名でなければ null。全角の英数字も受け付ける。</summary>
    internal static string? Candidate(string raw)
    {
        var text = TextChars.ToHalfWidth(raw);
        if (Frequency().Match(text) is { Success: true } frequency) return NameOf(double.Parse(frequency.Groups["f"].Value, CultureInfo.InvariantCulture));
        if (NoteName().Match(text) is { Success: true } note) return FrequencyOf(note);
        return null;
    }

    private static string? NameOf(double hz)
    {
        if (hz <= 0) return null;
        var number = (int)Math.Round(69 + (12 * Math.Log2(hz / 440)));
        return number is >= 0 and <= 127 ? Names[number % 12] + ((number / 12) - 1).ToString(CultureInfo.InvariantCulture) : null;
    }

    private static string? FrequencyOf(Match note)
    {
        var semitone = char.ToUpperInvariant(note.Groups["n"].Value[0]) switch
        {
            'C' => 0,
            'D' => 2,
            'E' => 4,
            'F' => 5,
            'G' => 7,
            'A' => 9,
            'B' => 11,
            var other => throw new InvalidOperationException($"音名の正規表現が {other} を通した"),
        };
        var accidental = note.Groups["a"].Value switch { "#" or "♯" => 1, "b" or "B" or "♭" => -1, _ => 0 };
        var number = ((int.Parse(note.Groups["o"].Value, CultureInfo.InvariantCulture) + 1) * 12) + semitone + accidental;
        if (number is < 0 or > 127) return null;
        var hz = Math.Round(440 * Math.Pow(2, (number - 69) / 12.0), 2);
        // 整数の周波数は小数を付けない (A4 → 440Hz)。それ以外は小数 2 桁にそろえる (C6 → 1046.50Hz)
        return (hz == Math.Floor(hz) ? hz.ToString("F0", CultureInfo.InvariantCulture) : hz.ToString("F2", CultureInfo.InvariantCulture)) + "Hz";
    }
}
