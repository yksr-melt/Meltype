// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.ClipboardHistory;

internal static class ClipboardPolicy
{
    public static ClipboardAccessState ResolveAccessState(bool enabled, bool osAllowed, bool securityDenied) =>
        enabled switch
        {
            false => ClipboardAccessState.AppDisabled,
            true when !osAllowed || securityDenied => ClipboardAccessState.OsDenied,
            true => ClipboardAccessState.Allowed,
        };

    public static bool CanObserveCopy(bool enabled, ClipboardField? field) =>
        enabled && field?.Access != ClipboardFieldAccess.Blocked;

    public static bool ShouldCaptureCopy(ClipboardField? atCopy, ClipboardField? now)
    {
        if (atCopy?.Access == ClipboardFieldAccess.Blocked || now?.Access == ClipboardFieldAccess.Blocked) return false;
        // 入力欄のない画面から通常欄に移ったときも、コピー元は通知時の画面のまま記録する。
        return atCopy == now || atCopy is null || atCopy.Access == ClipboardFieldAccess.NoField;
    }

    public static long NormalizeCopiedAt(long? copiedAtMs, long nowMs) =>
        copiedAtMs is > 0 && copiedAtMs <= nowMs ? copiedAtMs.Value : nowMs;

    public static long? PillExpiry(HistoryClip? latest, long nowMs, string? consumedCopyToken) =>
        latest is { CreatedAtMs: > 0 } && latest.CreatedAtMs <= nowMs
            && nowMs - latest.CreatedAtMs < ClipboardLimits.PillMaxOfferAgeMs && latest.CopyToken() != consumedCopyToken
            ? latest.CreatedAtMs + ClipboardLimits.PillMaxOfferAgeMs : null;

    public static bool AllowsCopy(ClipboardState current, long observedGeneration, bool observedEnabled,
        long copiedAtMs) =>
        current.Enabled && copiedAtMs >= current.EnabledAtMs &&
        observedEnabled && observedGeneration == current.Generation;

    public static bool AllowsAction(ClipboardState current, long observedGeneration, HistoryClip clip, long nowMs) =>
        current.Enabled && current.Generation == observedGeneration && clip.IsRetained(nowMs, current.RetentionMs);
}
