// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Conversion.Utility;

/// <summary>設定 Settings.CalculatorCandidates: 数字と + - * / ^ ( ) だけの式に、結果と「式=結果」を出す (issue #295)。</summary>
internal sealed class CalculatorConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input)
    {
        var raw = CompositionText.Raw(input.Text);
        if (!input.Context.Settings.CalculatorCandidates || input.Text.KanaInput || input.Text.Mode != DisplayMode.Auto || Calculator.Evaluate(raw) is not { } result) return null;
        return new([raw, result, $"{raw.TrimEnd('=')}={result}"], UtilityPlacement.Replace);
    }
}
