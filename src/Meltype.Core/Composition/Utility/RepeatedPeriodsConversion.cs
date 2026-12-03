// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Composition.Utility;

/// <summary>
/// ピリオド・カンマを 3 つ以上続けて打ったときは、句読点 (。。。・、、、) で入るので、打ったままの半角 (... ,,,) を候補に出す。
/// </summary>
internal sealed class RepeatedPeriodsConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input) =>
        CompositionText.Raw(input.Text) is { Length: >= 3 } raw && (raw.All(c => c == '.') || raw.All(c => c == ',')) ? new([raw], UtilityPlacement.Append) : null;
}
