// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Concurrent;
using System.Text.Json;

namespace Meltype.ClipboardHistory;

/// <summary>Android の設定画面・IME・定期ジョブが、同じデータフォルダーの履歴にアクセスする入口。</summary>
public static class ClipboardRequests
{
    private static readonly ConcurrentDictionary<string, ClipboardHistoryStore> Stores = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public static string Handle(string dataDirectory, string request)
    {
        ClipboardResponse response;
        try
        {
            var message = JsonSerializer.Deserialize(request, ClipboardJsonContext.Default.ClipboardRequest);
            response = message is null ? InvalidRequest() : Dispatch(dataDirectory, message);
        }
        catch (JsonException)
        {
            response = InvalidRequest();
        }
        return JsonSerializer.Serialize(response, ClipboardJsonContext.Default.ClipboardResponse);
    }

    private static ClipboardResponse Dispatch(string directory, ClipboardRequest r)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var store = Stores.GetOrAdd(path, static path => new ClipboardHistoryStore(path));
        return r.Op switch
        {
            "getState" => store.GetState(r.FieldNow, r.OsAllowed ?? true, r.SecurityDenied),
            "setEnabled" when r.Enabled is { } enabled => store.SetEnabled(enabled, r.Time),
            "setRetention" when r.Days is { } days => store.SetRetention(days, r.Time),
            "registerInternalCopy" when !string.IsNullOrWhiteSpace(r.Token) => RegisterInternalCopy(store, r.Token, r.SourcePackage),
            "enterEditor" => EnterEditor(store, r.SourcePackage),
            "leaveEditor" => LeaveEditor(store),
            "capture" when r.ObservedGeneration is not null => store.Capture(r),
            "list" when r.Filter is null || Enum.IsDefined(r.Filter.Value) => store.List(r.Time, r.Filter ?? ClipboardFilter.All),
            "get" when r.Id is { } id => store.Get(id, r.Time),
            "edit" when r.Id is { } id && r.ObservedGeneration is { } generation && r.Text is { } text =>
                store.Edit(id, generation, text, r.Time),
            "cleanLink" when r.Id is { } id && r.ObservedGeneration is { } generation => store.CleanLink(id, generation, r.Time),
            "delete" when r.Id is { } id && r.ObservedGeneration is { } generation => store.Delete(id, generation, r.Time),
            "prune" => new(PrunedCount: store.Prune(r.Time)),
            "consumePill" when r.Id is { } id && r.CreatedAtMs is { } createdAt => store.ConsumePill(id, createdAt),
            _ => InvalidRequest(),
        };
    }

    private static ClipboardResponse RegisterInternalCopy(ClipboardHistoryStore store, string token, string? sourcePackage)
    {
        store.Source.RegisterInternalCopy(token, sourcePackage);
        return new(Ok: true);
    }

    private static ClipboardResponse EnterEditor(ClipboardHistoryStore store, string? sourcePackage)
    {
        store.Source.EnterEditor(sourcePackage);
        return new(Ok: true);
    }

    private static ClipboardResponse LeaveEditor(ClipboardHistoryStore store)
    {
        store.Source.LeaveEditor();
        return new(Ok: true);
    }

    private static ClipboardResponse InvalidRequest() => new(Error: "頼みを読めませんでした。");
}

internal sealed record ClipboardRequest
{
    public string? Op { get; init; }
    public long? NowMs { get; init; }
    public bool? Enabled { get; init; }
    public int? Days { get; init; }
    public string? SourcePackage { get; init; }
    public string? Token { get; init; }
    public long? ObservedGeneration { get; init; }
    public bool ObservedEnabled { get; init; }
    public long? CopiedAtMs { get; init; }
    public bool IsSensitive { get; init; }
    public string? SelfPackage { get; init; }
    public ClipboardField? FieldAtCopy { get; init; }
    public ClipboardField? FieldNow { get; init; }
    public bool? OsAllowed { get; init; }
    public bool SecurityDenied { get; init; }
    public string? InternalToken { get; init; }
    public ClipboardCaptureItem?[] Items { get; init; } = [];
    public ClipboardFilter? Filter { get; init; }
    public long? Id { get; init; }
    public string? Text { get; init; }
    public long? CreatedAtMs { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public long Time => Math.Max(0, NowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
}

internal sealed record ClipboardResponse(
    ClipboardState? State = null, bool? HasAnyClips = null, bool? Changed = null,
    int? PrunedCount = null, bool? Ok = null, bool? Saved = null,
    HistoryClip[]? Clips = null, HistoryClip? Clip = null,
    string? NormalizedText = null, string? SourcePackage = null, string? ConsumedCopyToken = null,
    string? Error = null, ClipboardAccessState? Access = null, bool? CanObserveCopy = null);
