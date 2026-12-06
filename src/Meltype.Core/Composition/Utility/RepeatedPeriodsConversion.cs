// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Notation;

namespace Meltype.Composition.Utility;

/// <summary>
/// ピリオド・カンマを 3 つ以上続けて打ったときは打ったまま入るので、その数だけ設定の句点・読点を候補に出す (... → 。。。、,,,, → 、、、、)。
/// 候補は確定するときに句読点の設定を当てないので、ここで設定の句読点にする。
/// </summary>
internal sealed class RepeatedPeriodsConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input)
    {
        if (input.Reading is not { Length: >= 3 } reading) return null;
        var (comma, period) = Punctuation.Marks(input.Context.Settings.Punctuation);
        return reading.All(c => c == '.') ? new([new string(period, reading.Length)], UtilityPlacement.Append)
            : reading.All(c => c == ',') ? new([new string(comma, reading.Length)], UtilityPlacement.Append) : null;
    }
}
