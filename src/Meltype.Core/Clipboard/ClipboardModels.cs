// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using System.Text.Json.Serialization;

namespace Meltype.Clipboard;

internal enum ClipboardKind
{
    [JsonStringEnumMemberName("text")] Text,
    [JsonStringEnumMemberName("link")] Link,
    [JsonStringEnumMemberName("rich")] Rich,
    [JsonStringEnumMemberName("image")] Image,
    [JsonStringEnumMemberName("file")] File,
}
internal enum ClipboardFilter { All, Text, Link, Rich, Image, File }
internal enum ClipboardFieldAccess { NoField, Allowed, Blocked }
internal enum ClipboardAccessState
{
    [JsonStringEnumMemberName("initializing")] Initializing,
    [JsonStringEnumMemberName("appDisabled")] AppDisabled,
    [JsonStringEnumMemberName("osDenied")] OsDenied,
    [JsonStringEnumMemberName("allowed")] Allowed,
}

internal static class ClipboardLimits
{
    public const int DefaultRetentionDays = 30;
    public const long DayMs = 24L * 60 * 60 * 1000;
    public const int MaxText = 200_000;
    public const int MaxMediaBytes = 16 * 1024 * 1024;
    public const int MaxItemsPerCapture = 8;
    public const long PillMaxOfferAgeMs = 5L * 60 * 1000;
    public const long ScreenshotMaxAgeMs = 2L * 60 * 1000;
    public static IReadOnlyList<int> RetentionOptions { get; } = Array.AsReadOnly<int>([1, 7, 14, 30, 90, 180, 365]);
}

internal sealed record ClipboardSettings(
    bool? Enabled = null, long Generation = 0, long EnabledAtMs = 0, bool Migrated = false,
    bool LegacyMigrated = false, int? RetentionDays = null, string? ConsumedCopyToken = null,
    bool LegacyEnablePending = false)
{
    public ClipboardState Snapshot() => new(
        Enabled, Generation, EnabledAtMs, Migrated, LegacyMigrated,
        RetentionDays ?? ClipboardLimits.DefaultRetentionDays, ConsumedCopyToken);
}

internal sealed record ClipboardState(
    bool? Enabled, long Generation, long EnabledAtMs, bool Migrated, bool LegacyMigrated,
    int RetentionDays, string? ConsumedCopyToken)
{
    public long RetentionMs => RetentionDays * ClipboardLimits.DayMs;
    public IReadOnlyList<int> RetentionOptions { get; } = ClipboardLimits.RetentionOptions;
    public long PillMaxOfferAgeMs { get; } = ClipboardLimits.PillMaxOfferAgeMs;
}

internal sealed record ClipboardField(bool IsNoField = false, bool IsPassword = false, bool IsPrivate = false,
    string? PackageName = null, long? EditorId = null)
{
    [JsonIgnore]
    public ClipboardFieldAccess Access => IsPassword || IsPrivate ? ClipboardFieldAccess.Blocked
        : IsNoField ? ClipboardFieldAccess.NoField : ClipboardFieldAccess.Allowed;
}

internal sealed record HistoryClip(
    long Id, ClipboardKind Kind, [property: JsonRequired] string Text, string? Html,
    [property: JsonRequired] string Mime, string? FileName, string? StoredName, long CreatedAtMs, string? SourcePackage = null)
{
    public bool IsMedia => Kind is ClipboardKind.Image or ClipboardKind.File;
    public bool CanCleanUrl => Kind == ClipboardKind.Link && ClipboardUrl.StripParameters(Text) != Text;

    public bool IsRetained(long nowMs, long retentionMs) => CreatedAtMs >= nowMs - retentionMs;
    public string CopyToken() => CopyToken(Id, CreatedAtMs);
    public static string CopyToken(long id, long createdAt) => string.Create(CultureInfo.InvariantCulture, $"{id}:{createdAt}");
}

internal sealed record ClipboardCaptureItem(
    string? Text = null, string? Html = null, string? Uri = null, string? Mime = null,
    string? FileName = null, string? StoredName = null, string? ProviderPackage = null);

internal sealed record ClipboardEntry(
    [property: JsonRequired] HistoryClip Clip, [property: JsonRequired] string Fingerprint);

internal sealed record ClipboardHistory(
    long NextId, [property: JsonRequired, JsonPropertyName("clips")] ClipboardEntry[] Entries)
{
    public static ClipboardHistory Empty { get; } = new(1, []);
}
