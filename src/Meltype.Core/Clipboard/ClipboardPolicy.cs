// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Clipboard;

internal static class ClipboardPolicy
{
    public static ClipboardAccessState ResolveAccessState(bool? enabled, bool osAllowed, bool securityDenied) =>
        enabled switch
        {
            null => ClipboardAccessState.Initializing,
            false => ClipboardAccessState.AppDisabled,
            true when !osAllowed || securityDenied => ClipboardAccessState.OsDenied,
            true => ClipboardAccessState.Allowed,
        };

    public static bool CanObserveCopy(bool? enabled, ClipboardField? field) =>
        enabled != false && field?.Access != ClipboardFieldAccess.Blocked;

    public static bool ShouldCaptureCopy(ClipboardField? atCopy, ClipboardField? now)
    {
        if (atCopy?.Access == ClipboardFieldAccess.Blocked || now?.Access == ClipboardFieldAccess.Blocked) return false;
        // 入力欄のない画面から通常欄に移ったときも、コピー元は通知時の画面のまま記録する。
        return atCopy == now || atCopy is null || atCopy.Access == ClipboardFieldAccess.NoField;
    }

    public static long NormalizeCopiedAt(long? copiedAtMs, long nowMs) =>
        copiedAtMs is > 0 && copiedAtMs <= nowMs ? copiedAtMs.Value : nowMs;

    public static bool AllowsCopy(ClipboardState current, long observedGeneration, bool? observedEnabled,
        long copiedAtMs) =>
        current.Enabled == true && copiedAtMs >= current.EnabledAtMs &&
        ((observedEnabled == true && observedGeneration == current.Generation) ||
         (observedEnabled is null && current.Migrated && observedGeneration == current.Generation - 1));

    public static bool AllowsAction(ClipboardState current, long observedGeneration, HistoryClip clip, long nowMs) =>
        current.Enabled == true && current.Generation == observedGeneration && clip.IsRetained(nowMs, current.RetentionMs);

    public static bool IsScreenshotEligible(string name, string folder, long id, long lastId, long capturedAtMs,
        long allowedFromMs, long nowMs) =>
        id != lastId && capturedAtMs >= allowedFromMs &&
        capturedAtMs >= nowMs - ClipboardLimits.ScreenshotMaxAgeMs && capturedAtMs <= nowMs &&
        (folder.Contains("screenshot", StringComparison.OrdinalIgnoreCase) ||
         folder.Contains("スクリーンショット", StringComparison.Ordinal) ||
         name.StartsWith("screenshot", StringComparison.OrdinalIgnoreCase) ||
         name.StartsWith("スクリーンショット", StringComparison.Ordinal));
}
