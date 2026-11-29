// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 rankoi

using Meltype.Dictionary;

namespace Meltype.Composition.Utility;

/// <summary>登録済み物質名の化学式と質量を通常の変換候補に追加する。</summary>
internal sealed class ChemicalFormulaConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input) =>
        input.Reading is { } reading && ChemicalNameCatalog.Lookup(reading) is { Count: > 0 } candidates
            ? new(candidates, UtilityPlacement.Append)
            : null;
}
