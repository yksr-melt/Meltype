// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Libraries.Chars;

namespace Meltype.Composition.Utility;

/// <summary>設定「クリップボードの文字を変換候補に出す」: くりっぷぼーど・ぺーすと に、クリップボードの文字 (1 行) を出す。</summary>
internal sealed class ClipboardConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input) =>
        input.Reading is "くりっぷぼーど" or "ぺーすと" && input.Context.Settings.ClipboardCandidates && TextChars.CandidateLine(input.Context.Clipboard()) is { } line
            ? new([line], UtilityPlacement.Append)
            : null;
}
