// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Meltype.ClipboardHistory;

/// <summary>Android の設定画面・IME・定期ジョブが、同じデータフォルダーの履歴にアクセスする入口。</summary>
public sealed class ClipboardRequests
{
    private readonly ConcurrentDictionary<string, ClipboardHistoryStore> _stores = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public string Handle(string dataDirectory, string request)
    {
        ClipboardResponse response;
        try
        {
            var message = JsonSerializer.Deserialize(request, ClipboardJsonContext.Default.ClipboardRequest);
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory));
            response = message?.Apply(_stores.GetOrAdd(path, static path => new ClipboardHistoryStore(path))) ?? InvalidRequest();
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            response = InvalidRequest();
        }
        return JsonSerializer.Serialize(response, ClipboardJsonContext.Default.ClipboardResponse);
    }

    internal static ClipboardResponse InvalidRequest() => new(Error: "頼みを読めませんでした。");
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(GetState), "getState")]
[JsonDerivedType(typeof(SetEnabled), "setEnabled")]
[JsonDerivedType(typeof(SetRetention), "setRetention")]
[JsonDerivedType(typeof(RegisterInternalCopy), "registerInternalCopy")]
[JsonDerivedType(typeof(EnterEditor), "enterEditor")]
[JsonDerivedType(typeof(LeaveEditor), "leaveEditor")]
[JsonDerivedType(typeof(Capture), "capture")]
[JsonDerivedType(typeof(ListClips), "list")]
[JsonDerivedType(typeof(GetClip), "get")]
[JsonDerivedType(typeof(Edit), "edit")]
[JsonDerivedType(typeof(CleanLink), "cleanLink")]
[JsonDerivedType(typeof(Delete), "delete")]
[JsonDerivedType(typeof(Prune), "prune")]
[JsonDerivedType(typeof(ConsumePill), "consumePill")]
internal abstract record ClipboardRequest
{
    public long? NowMs { get; init; }
    [JsonIgnore]
    public long Time => Math.Max(0, NowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    internal abstract ClipboardResponse Apply(ClipboardHistoryStore store);
}

internal sealed record GetState(ClipboardField? FieldNow = null, bool OsAllowed = true, bool SecurityDenied = false) : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store) =>
        store.GetState(FieldNow, OsAllowed, SecurityDenied);
}

internal sealed record SetEnabled(bool Enabled) : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store) =>
        store.SetEnabled(Enabled, Time);
}

internal sealed record SetRetention(int Days) : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store) =>
        store.SetRetention(Days, Time);
}

internal sealed record RegisterInternalCopy(string Token, string? SourcePackage = null) : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store)
    {
        if (string.IsNullOrWhiteSpace(Token)) return ClipboardRequests.InvalidRequest();
        store.Source.RegisterInternalCopy(Token, SourcePackage);
        return new(Ok: true);
    }
}

internal sealed record EnterEditor(string? SourcePackage = null) : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store)
    {
        store.Source.EnterEditor(SourcePackage);
        return new(Ok: true);
    }
}

internal sealed record LeaveEditor : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store)
    {
        store.Source.LeaveEditor();
        return new(Ok: true);
    }
}

internal sealed record Capture : ClipboardRequest
{
    public required long ObservedGeneration { get; init; }
    public required bool ObservedEnabled { get; init; }
    public long? CopiedAtMs { get; init; }
    public bool IsSensitive { get; init; }
    public string? SelfPackage { get; init; }
    public ClipboardField? FieldAtCopy { get; init; }
    public ClipboardField? FieldNow { get; init; }
    public bool OsAllowed { get; init; } = true;
    public bool SecurityDenied { get; init; }
    public string? InternalToken { get; init; }
    public required ClipboardCaptureItem?[] Items { get; init; }

    internal override ClipboardResponse Apply(ClipboardHistoryStore store) =>
        store.Capture(this);
}

internal sealed record ListClips(ClipboardFilter Filter = ClipboardFilter.All) : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store) =>
        Enum.IsDefined(Filter) ? store.List(Time, Filter) : ClipboardRequests.InvalidRequest();
}

internal sealed record GetClip(long Id) : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store) =>
        store.Get(Id, Time);
}

internal sealed record Edit(long Id, long ObservedGeneration, string Text) : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store) =>
        store.Edit(Id, ObservedGeneration, Text, Time);
}

internal sealed record CleanLink(long Id, long ObservedGeneration) : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store) =>
        store.CleanLink(Id, ObservedGeneration, Time);
}

internal sealed record Delete(long Id, long ObservedGeneration) : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store) =>
        store.Delete(Id, ObservedGeneration, Time);
}

internal sealed record Prune : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store) =>
        new(PrunedCount: store.Prune(Time));
}

internal sealed record ConsumePill(long Id, long CreatedAtMs) : ClipboardRequest
{
    internal override ClipboardResponse Apply(ClipboardHistoryStore store) =>
        store.ConsumePill(Id, CreatedAtMs);
}

internal sealed record ClipboardResponse(
    ClipboardState? State = null, bool? Changed = null,
    int? PrunedCount = null, bool? Ok = null, bool? Saved = null,
    HistoryClip[]? Clips = null, HistoryClip? Clip = null,
    string? NormalizedText = null, string? SourcePackage = null, long? PillExpiresAtMs = null,
    string? Error = null, ClipboardAccessState? Access = null, bool? CanObserveCopy = null);
