// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Notation;

namespace Meltype.Composition.Utility;

/// <summary>
/// ピリオド・カンマが 3 つ以上続くときは、打った数だけ設定の句点・読点を候補に出す (.... → 。。。。、,,, → 、、、)。
/// 少数のピリオド・カンマは通常の句読点として扱う。候補は確定するときに句読点の設定を当てないので、ここで設定の句読点にする。
/// 読みは , も . にした形 (,,, → ...) なので、打った文字で見分ける。
/// </summary>
internal sealed class RepeatedPeriodsConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input)
    {
        if (input.Reading is not { Length: >= 3 } reading || !reading.All(c => c == '.')) return null;
        var marks = Punctuation.Marks(input.Context.Settings.Punctuation);
        var mark = CompositionText.Raw(input.Text) is { Length: >= 3 } raw && raw.All(c => c == ',') ? marks.Comma : marks.Period;
        return new([new string(mark, reading.Length)], UtilityPlacement.Append);
    }
}
