// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.RegularExpressions;

namespace Meltype.Conversion.Utility;

/// <summary>
/// ダイスの記法 (N 個の M 面ダイス。2d6) に、振った結果を出す (2d6 → 9 / 2d6 = 4 + 5 = 9)。
/// 変換を始めたときに 1 回だけ振るので、候補を選び直しても出目は変わらない。乱数なので学習しない。
/// </summary>
internal sealed partial class DiceConversion : IUtilityConversion
{
    // 個数と面数の上限: 合計が int に収まり、内訳の候補が一覧で読める長さ (100 個まで) にする
    private const int MaxCount = 100;
    private const int MaxFaces = 10000;

    [GeneratedRegex("^(?<n>[1-9][0-9]{0,2})[dD](?<m>[1-9][0-9]{0,4})$")]
    private static partial Regex DiceNotation();

    public UtilityCandidates? Convert(UtilityInput input) =>
        input.Text.KanaInput ? null : Roll(input.Text.Raw, Random.Shared) is { } candidates ? new(candidates, UtilityPlacement.Append) : null;

    /// <summary>ダイスの記法でなければ null。</summary>
    internal static string[]? Roll(string raw, Random random)
    {
        if (DiceNotation().Match(raw) is not { Success: true } match) return null;
        var count = int.Parse(match.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var faces = int.Parse(match.Groups["m"].Value, System.Globalization.CultureInfo.InvariantCulture);
        if (count > MaxCount || faces > MaxFaces) return null;
        var rolls = Enumerable.Range(0, count).Select(_ => random.Next(1, faces + 1)).ToList();
        var total = rolls.Sum().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var detail = count == 1 ? $"{raw} = {total}" : $"{raw} = {string.Join(" + ", rolls)} = {total}";
        return [total, detail];
    }
}
