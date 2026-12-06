// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Libraries.Chars;

namespace Meltype.Composition.Utility;

/// <summary>
/// クリップボードの文字列から追加の 1 行候補を作る拡張ポイント。
/// 既定では IME 側でクリップボードの情報を改変しないためフォーマッターを登録せず、
/// 複数行の 1 行化や URL 整形などのクリーンアップ候補を後から独立して差し込める形に留める。
/// </summary>
internal interface IClipboardFormatter
{
    IEnumerable<string> Format(string clipboard);
}

/// <summary>
/// 設定「クリップボードの文字を変換候補に出す」:
/// - `くりっぷぼーど` / `ぺーすと` / `くりっぷ` / `はりつけ` / `clip` / `paste`: 通常候補の後ろにクリップボードの文字 (1 行) を足す (Append)
/// - `clip()` / `paste()`: クリップボードの文字だけを先頭に出す (Replace)
/// 変換した瞬間に 1 回だけ読み、すべての候補は学習しない (<see cref="UtilityCandidates.Learnable"/> = false)。
/// </summary>
internal sealed class ClipboardConversion(IReadOnlyList<IClipboardFormatter>? formatters = null) : IUtilityConversion
{
    private enum TriggerKind { None, General, Function }

    private readonly IReadOnlyList<IClipboardFormatter> _formatters = formatters ?? [];

    public UtilityCandidates? Convert(UtilityInput input)
    {
        if (!input.Context.Settings.ClipboardCandidates) return null;
        var trigger = MatchTrigger(input);
        if (trigger == TriggerKind.None) return null;
        var clipboard = input.Context.Clipboard();
        if (string.IsNullOrWhiteSpace(clipboard)) return null;

        var candidates = BuildCandidates(clipboard);
        if (candidates.Count == 0) return null;
        if (trigger == TriggerKind.Function)
        {
            var raw = CompositionText.Raw(input.Text);
            if (!candidates.Contains(raw, StringComparer.Ordinal)) candidates.Add(raw);
        }
        return new(candidates, trigger == TriggerKind.Function ? UtilityPlacement.Replace : UtilityPlacement.Append) { Learnable = false };
    }

    internal static bool IsFunctionTrigger(string raw) =>
        raw.Trim().ToLowerInvariant() is "clip()" or "paste()";

    private static TriggerKind MatchTrigger(UtilityInput input)
    {
        var raw = !input.Text.KanaInput ? CompositionText.Raw(input.Text).ToLowerInvariant() : null;
        if (raw is not null && IsFunctionTrigger(raw)) return TriggerKind.Function;
        if (input.Reading is "くりっぷぼーど" or "ぺーすと" or "くりっぷ" or "はりつけ" || raw is "clip" or "paste") return TriggerKind.General;
        return TriggerKind.None;
    }

    internal List<string> BuildCandidates(string clipboard)
    {
        var candidates = new List<string>();
        void Add(string? candidate)
        {
            if (TextChars.CandidateLine(candidate) is { } valid && !candidates.Contains(valid, StringComparer.Ordinal))
                candidates.Add(valid);
        }

        // まずは元の 1 行テキストを無改変で候補にする (既定ではクリップボードの情報を変更しない)
        Add(clipboard);
        foreach (var formatter in _formatters)
        {
            foreach (var formatted in formatter.Format(clipboard))
                Add(formatted);
        }
        return candidates;
    }
}
