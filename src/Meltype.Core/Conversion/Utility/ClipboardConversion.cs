// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Libraries.Chars;

namespace Meltype.Conversion.Utility;

/// <summary>
/// 設定 Settings.ClipboardCandidates:
/// - `くりっぷぼーど` / `ぺーすと` / `くりっぷ` / `はりつけ` / `clip` / `paste`: 通常候補の後ろにクリップボードの文字 (1 行) を足す (Append)
/// - `clip()` / `paste()`: クリップボードの文字だけを先頭に出す (関数記法)
/// 変換した瞬間に 1 回だけ読み、すべての候補は学習しない (<see cref="UtilityCandidates.Learnable"/> = false)。
/// </summary>
internal sealed class ClipboardConversion : IUtilityConversion, IFunctionConversion
{
    public UtilityCandidates? Convert(UtilityInput input)
    {
        if (!input.Context.Settings.ClipboardCandidates) return null;
        var raw = !input.Text.KanaInput ? CompositionText.Raw(input.Text).ToLowerInvariant() : null;
        if (input.Reading is not ("くりっぷぼーど" or "ぺーすと" or "くりっぷ" or "はりつけ") && raw is not ("clip" or "paste"))
            return null;
        return TextChars.CandidateLine(input.Context.Clipboard()) is { } line
            ? new([line], UtilityPlacement.Append) { Learnable = false }
            : null;
    }

    public Func<UtilityContext, IReadOnlyList<FunctionCandidate>>? Parse(string name, string args, Config.Settings settings)
    {
        if (!settings.ClipboardCandidates || args.Length > 0 || name is not ("clip" or "paste")) return null;
        return context => TextChars.CandidateLine(context.Clipboard()) is { } line ? [new FunctionCandidate(line)] : [];
    }
}
