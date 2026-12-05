// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text;
using System.Text.Json;
using Meltype.Config;
using Meltype.Diagnostics;

namespace Meltype.Clipboard;

internal sealed class ClipboardHistoryStore(string directory, Action? beforeHistoryReplace = null)
{
    private const string HistoryFileName = "clipboard-history.json";
    private const string SettingsFileName = "clipboard-settings.json";
    private const string MediaDirectoryName = "clipboard-media";
    // Kotlin の UTF-8 変換と同じく、切り詰めで残った単独サロゲートを '?' にする。
    private static readonly Encoding ClipboardUtf8 = Encoding.GetEncoding(
        "UTF-8", new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback);

    // 履歴の操作は直列化する。許可の切り替えと排他にするディスク操作は履歴の rename だけ。
    private readonly Lock _historyLock = new();
    private readonly Lock _settingsFileLock = new();
    private readonly Lock _stateLock = new();
    private ClipboardSettings? _settings;
    private ClipboardSettings? _savedSettings;
    private ClipboardHistory? _history;

    public ClipboardSourceTracker Source { get; } = new();

    public ClipboardResponse GetState(ClipboardField? field, bool osAllowed, bool securityDenied)
    {
        EnsureSettings();
        lock (_historyLock)
        {
            var hasAny = History().Entries.Length > 0;
            var state = State();
            return new(State: state, HasAnyClips: hasAny,
                Access: ClipboardPolicy.ResolveAccessState(state.Enabled, osAllowed, securityDenied),
                CanObserveCopy: ClipboardPolicy.CanObserveCopy(state.Enabled, field));
        }
    }

    public ClipboardResponse SetEnabled(bool enabled, long now)
    {
        EnsureSettings();
        bool changed;
        lock (_stateLock)
        {
            var previous = _settings!;
            changed = previous.Enabled != enabled;
            if (changed)
                _settings = previous with
                {
                    Enabled = enabled,
                    Generation = previous.Generation + 1,
                    EnabledAtMs = enabled ? now : 0,
                    Migrated = false,
                    LegacyEnablePending = false,
                };
        }
        SaveSettings();
        return new(State: State(), Changed: changed);
    }

    public ClipboardResponse SetRetention(int days, long now)
    {
        EnsureSettings();
        if (!ClipboardLimits.RetentionOptions.Contains(days))
            return new(State: State(), Error: "保存期間が選択肢にありません。");

        lock (_stateLock) _settings = _settings! with { RetentionDays = days };
        SaveSettings();
        int pruned = Prune(now);
        return new(State: State(), PrunedCount: pruned);
    }

    public ClipboardResponse FinishMigration(ClipboardRequest request)
    {
        EnsureSettings();
        int imported = 0;
        bool migrated = false;
        lock (_historyLock)
        {
            if (!Settings().LegacyMigrated)
            {
                // History() が破損したファイルを退避する前に、現行形式を使った形跡を調べる。
                bool freshHistory = !File.Exists(Path.Combine(directory, HistoryFileName)) &&
                    !File.Exists(Path.Combine(directory, HistoryFileName + ".broken")) &&
                    !File.Exists(Path.Combine(directory, SettingsFileName + ".broken"));
                var history = History();
                var entries = history.Entries.ToList();
                long nextId = history.NextId;
                var legacyToken = request.HasLegacyDatabase ? request.LegacyConsumedCopyToken : null;
                // 非公開の旧版 SQLite から変換済みの行を受け取る。v1 のコピー元は null のまま引き継ぐ。
                foreach (var clip in (request.HasLegacyDatabase ? request.LegacyClips : null) ?? [])
                {
                    if (clip is null || clip.Id <= 0 || clip.Id == long.MaxValue || !Enum.IsDefined(clip.Kind)) continue;
                    var fingerprint = Fingerprint(clip);
                    // 転送が途中で失敗した場合は、旧 DB を残して再試行できるようにする。
                    if (fingerprint is null)
                        return new(State: State(), Migrated: false, Error: "移行するクリップボードのメディアを読めませんでした。");

                    var existing = entries.Find(entry => entry.Fingerprint == fingerprint);
                    if (existing is not null)
                    {
                        if (legacyToken == clip.CopyToken()) legacyToken = existing.Clip.CopyToken();
                        continue;
                    }

                    var importedClip = entries.Exists(entry => entry.Clip.Id == clip.Id)
                        ? clip with { Id = nextId }
                        : clip;
                    nextId = Math.Max(nextId, importedClip.Id + 1);
                    entries.Add(new(importedClip, fingerprint));
                    if (legacyToken == clip.CopyToken()) legacyToken = importedClip.CopyToken();
                    imported++;
                }

                bool legacyAllows = request.HasLegacyDatabase && (request.LegacyEnabled ?? request.HasExistingClips);
                // 履歴を書いた直後に終了しても、移行が始めた履歴だと分かるように許可の判断を先に保存する。
                // 完了するまでは履歴を有効にせず、その間に現行版で設定を変更した場合は現行の設定を使う。
                if (imported > 0 && freshHistory && legacyAllows)
                {
                    lock (_stateLock)
                        if (_settings!.Enabled is null) _settings = _settings with { LegacyEnablePending = true };
                    SaveSettings();
                }

                // 完了印より先に履歴を保存する。再試行では同じ内容を重複登録しない。
                if (imported > 0)
                    Commit(new(nextId, entries.ToArray()));

                lock (_stateLock)
                {
                    var previous = _settings!;
                    migrated = true;
                    _settings = previous with
                    {
                        Enabled = previous.Enabled ?? (legacyAllows && (freshHistory || previous.LegacyEnablePending)),
                        Generation = previous.Enabled is null ? previous.Generation + 1 : previous.Generation,
                        Migrated = previous.Enabled is null || previous.Migrated,
                        LegacyMigrated = true,
                        LegacyEnablePending = false,
                        RetentionDays = previous.RetentionDays ??
                            ValidRetention(request.HasLegacyDatabase ? request.LegacyRetentionDays : null),
                        ConsumedCopyToken = previous.ConsumedCopyToken ?? legacyToken,
                    };
                }
            }
        }
        SaveSettings();
        return new(State: State(), Migrated: migrated, ImportedCount: imported);
    }

    public ClipboardResponse Capture(ClipboardRequest request)
    {
        EnsureSettings();
        long now = request.Time;
        long copiedAt = ClipboardPolicy.NormalizeCopiedAt(request.CopiedAtMs, now);
        bool CanWrite() => ClipboardPolicy.AllowsCopy(State(), request.ObservedGeneration ?? -1, request.ObservedEnabled, copiedAt);
        lock (_historyLock)
        {
            // 履歴を読めなければ一時ファイルを保持する。既存の履歴が参照している可能性がある。
            var history = History();
            try
            {
                if (request.IsSensitive || request.OsAllowed == false || request.SecurityDenied ||
                    !ClipboardPolicy.ShouldCaptureCopy(request.FieldAtCopy, request.FieldNow) || !CanWrite())
                    return new(State: State(), Saved: false);

                var self = request.SelfPackage ?? "";
                var source = Source.Resolve(self, request.FieldAtCopy, request.InternalToken);
                if (source is null) return new(State: State(), Saved: false);

                var entries = history.Entries.ToList();
                long nextId = history.NextId;
                bool saved = false;
                foreach (var item in request.Items.Take(ClipboardLimits.MaxItemsPerCapture))
                {
                    if (!CanWrite()) return new(State: State(), Saved: false);
                    if (item is null) continue;
                    var clip = MakeClip(item, self, source, copiedAt);
                    if (clip is null) continue;
                    var fingerprint = Fingerprint(clip);
                    if (fingerprint is null)
                    {
                        // 画像を読めなかった場合も OS からテキストが渡っていれば記録できる。
                        clip = MakeClip(item with { StoredName = null }, self, source, copiedAt);
                        if (clip is null) continue;
                        fingerprint = Fingerprint(clip);
                    }
                    Upsert(entries, clip, fingerprint!, ref nextId);
                    saved = true;
                }
                if (!saved) return new(State: State(), Saved: false);

                RemoveExpired(entries, now, State().RetentionMs);
                if (!Commit(new(nextId, entries.ToArray()), CanWrite))
                    return new(State: State(), Saved: false);
                return VisibleResponse(now) with { Saved = true };
            }
            finally
            {
                DeleteUnusedMedia(request.Items.Select(item => item?.StoredName));
            }
        }
    }

    public ClipboardResponse List(long now, ClipboardFilter filter)
    {
        EnsureSettings();
        lock (_historyLock) return VisibleResponse(now, filter);
    }

    public ClipboardResponse Get(long id, long now)
    {
        EnsureSettings();
        lock (_historyLock)
        {
            var state = State();
            var clip = state.Enabled == true ? FindClip(id) : null;
            return new(State: state, Clip: clip?.IsRetained(now, state.RetentionMs) == true ? clip : null);
        }
    }

    public ClipboardResponse Edit(long id, long generation, string text, long now) =>
        ChangeClip(id, generation, now, text, cleanLink: false);

    public ClipboardResponse CleanLink(long id, long generation, long now) =>
        ChangeClip(id, generation, now, text: null, cleanLink: true);

    private ClipboardResponse ChangeClip(long id, long generation, long now, string? text, bool cleanLink)
    {
        EnsureSettings();
        lock (_historyLock)
        {
            var history = History();
            var previous = FindClip(id);
            if (previous is null || previous.IsMedia || !ClipboardPolicy.AllowsAction(State(), generation, previous, now))
                return new(State: State(), Ok: false);

            var value = cleanLink && previous.CanCleanUrl ? ClipboardUrl.StripParameters(previous.Text) : text;
            if (string.IsNullOrWhiteSpace(value)) return new(State: State(), Ok: false);

            var replacement = TextClip(value, html: null, previous.CreatedAtMs, previous.SourcePackage) with { Id = id };
            var fingerprint = Fingerprint(replacement)!;
            var entries = history.Entries.ToList();
            int duplicate = entries.FindIndex(entry => entry.Clip.Id != id && entry.Fingerprint == fingerprint);
            if (duplicate >= 0)
            {
                if (!cleanLink) return new(State: State(), Ok: false, Error: "同じ内容がすでにあります。");
                // 整理後のリンクが既にある場合は、元の行を残し整理済みの行を再コピーとして更新する。
                var existing = entries[duplicate].Clip;
                replacement = existing with { CreatedAtMs = now, SourcePackage = previous.SourcePackage ?? existing.SourcePackage };
                entries[duplicate] = new(replacement, fingerprint);
                RemoveExpired(entries, now, State().RetentionMs);
            }
            else
            {
                entries[entries.FindIndex(entry => entry.Clip.Id == id)] = new(replacement, fingerprint);
            }

            if (!Commit(new(history.NextId, entries.ToArray()), () => ClipboardPolicy.AllowsAction(State(), generation, previous, now)))
                return new(State: State(), Ok: false);
            var response = VisibleResponse(now);
            return response with
            {
                Ok = true,
                Clip = response.State?.Enabled == true ? replacement : null,
                NormalizedText = cleanLink ? value : null,
                SourcePackage = cleanLink ? previous.SourcePackage : null,
            };
        }
    }

    public ClipboardResponse Delete(long id, long generation, long now)
    {
        EnsureSettings();
        lock (_historyLock)
        {
            var history = History();
            var clip = FindClip(id);
            if (clip is null || !ClipboardPolicy.AllowsAction(State(), generation, clip, now) ||
                !Commit(new(history.NextId, history.Entries.Where(entry => entry.Clip.Id != id).ToArray()),
                    () => ClipboardPolicy.AllowsAction(State(), generation, clip, now)))
                return new(State: State(), Ok: false);

            return VisibleResponse(now) with { Ok = true };
        }
    }

    public int Prune(long now)
    {
        EnsureSettings();
        lock (_historyLock)
        {
            var history = History();
            var entries = history.Entries.ToList();
            int removed = RemoveExpired(entries, now, State().RetentionMs);
            if (removed > 0) Commit(new(history.NextId, entries.ToArray()));
            SweepOrphans(now);
            return removed;
        }
    }

    public ClipboardResponse ConsumePill(long id, long createdAt)
    {
        EnsureSettings();
        lock (_stateLock)
        {
            // 許可を外した後に届いた貼り付け済み通知では設定を書き換えない。
            if (_settings!.Enabled != true) return new(State: _settings.Snapshot(), Ok: false);
            _settings = _settings with
            {
                ConsumedCopyToken = HistoryClip.CopyToken(id, createdAt),
            };
        }
        SaveSettings();
        var state = State();
        return new(State: state, ConsumedCopyToken: state.ConsumedCopyToken);
    }

    private ClipboardState State()
    {
        var state = Settings().Snapshot();
        // Android が移行完了を見て旧 DB を消せるのは、完了印を保存した後だけ。
        return state.LegacyMigrated && Volatile.Read(ref _savedSettings)?.LegacyMigrated != true
            ? state with { LegacyMigrated = false }
            : state;
    }

    private ClipboardSettings Settings()
    {
        lock (_stateLock) return _settings!;
    }

    private void EnsureSettings()
    {
        lock (_stateLock)
            if (_settings is not null) return;

        lock (_settingsFileLock)
        {
            if (_savedSettings is not null) return;
            ClipboardSettings settings = new();
            if (!DataFile.Load(Path.Combine(directory, SettingsFileName), "クリップボードの設定", content =>
                {
                    var loaded = JsonSerializer.Deserialize(content, ClipboardJsonContext.Default.ClipboardSettings)
                        ?? throw new InvalidDataException("設定がありません。");
                    settings = loaded with { RetentionDays = ValidRetention(loaded.RetentionDays) };
                }))
                throw new IOException("クリップボードの設定を読めませんでした。");
            lock (_stateLock) _settings = _savedSettings = settings;
        }
    }

    private void SaveSettings()
    {
        lock (_settingsFileLock)
        {
            var settings = Settings();
            if (ReferenceEquals(_savedSettings, settings)) return;

            var path = Path.Combine(directory, SettingsFileName);
            try
            {
                DataFile.Write(path, temporary =>
                {
                    using var stream = File.Create(temporary);
                    JsonSerializer.Serialize(stream, settings, ClipboardJsonContext.Default.ClipboardSettings);
                });
            }
            finally
            {
                DeleteOwnedFile(path + ".tmp");
            }
            Volatile.Write(ref _savedSettings, settings);
        }
    }

    private ClipboardHistory History()
    {
        if (_history is not null) return _history;
        var history = ClipboardHistory.Empty;
        if (!DataFile.Load(Path.Combine(directory, HistoryFileName), "クリップボード履歴", content =>
            {
                var loaded = JsonSerializer.Deserialize(content, ClipboardJsonContext.Default.ClipboardHistory);
                if (loaded is null || loaded.NextId < 1 ||
                    loaded.Entries.Any(entry => entry?.Clip is not { } clip ||
                        !Enum.IsDefined(clip.Kind) || clip.Id < 1 || clip.Id >= loaded.NextId ||
                        (clip.IsMedia ? !IsOwnedName(clip.StoredName) : clip.StoredName is not null)) ||
                    loaded.Entries.Select(entry => entry.Clip.Id).Distinct().Count() != loaded.Entries.Length ||
                    loaded.Entries.Select(entry => entry.Fingerprint).Distinct(StringComparer.Ordinal).Count() != loaded.Entries.Length)
                    throw new InvalidDataException("クリップボード履歴の形式が正しくありません。");
                history = loaded;
            }))
            throw new IOException("クリップボード履歴を読めませんでした。");
        return _history = history;
    }

    private bool Commit(ClipboardHistory updated, Func<bool>? canWrite = null)
    {
        var path = Path.Combine(directory, HistoryFileName);
        try
        {
            if (!DataFile.Write(path, temporary =>
            {
                using var stream = File.Create(temporary);
                JsonSerializer.Serialize(stream, updated, ClipboardJsonContext.Default.ClipboardHistory);
            }, replace =>
            {
                // 世代照合と rename の間に許可解除が確定しないようにする。
                lock (_stateLock)
                {
                    if (canWrite?.Invoke() == false) return false;
                    beforeHistoryReplace?.Invoke();
                    replace();
                    return true;
                }
            })) return false;
        }
        finally
        {
            DeleteOwnedFile(path + ".tmp");
        }
        var previous = _history!;
        _history = updated;
        // 履歴の置換を先に済ませる。失敗時に元の行が参照するファイルを消してはいけない。
        DeleteUnusedMedia(previous.Entries.Select(entry => entry.Clip.StoredName));
        return true;
    }

    private ClipboardResponse VisibleResponse(long now, ClipboardFilter filter = ClipboardFilter.All)
    {
        var state = State();
        return new(State: state, Clips: state.Enabled == true
            ? History().Entries.Select(entry => entry.Clip)
                .Where(clip => clip.IsRetained(now, state.RetentionMs) && MatchesFilter(clip.Kind, filter))
                .OrderByDescending(clip => clip.CreatedAtMs).ThenByDescending(clip => clip.Id).ToArray()
            : []);
    }

    private HistoryClip? FindClip(long id) => Array.Find(History().Entries, entry => entry.Clip.Id == id)?.Clip;

    private static bool MatchesFilter(ClipboardKind kind, ClipboardFilter filter) => filter switch
    {
        ClipboardFilter.Text => kind == ClipboardKind.Text,
        ClipboardFilter.Link => kind == ClipboardKind.Link,
        ClipboardFilter.Rich => kind == ClipboardKind.Rich,
        ClipboardFilter.Image => kind == ClipboardKind.Image,
        ClipboardFilter.File => kind == ClipboardKind.File,
        _ => true,
    };

    private static HistoryClip? MakeClip(ClipboardCaptureItem item, string self, ClipboardSource source, long copiedAt)
    {
        var package = source.PackageName ?? (source.PreserveExisting ? null : ClipboardSourceTracker.ExternalPackage(item.ProviderPackage, self));
        if (item.Uri is { } uri && ClipboardUrl.IsNetworkUrl(uri))
            return new(0, ClipboardKind.Link, Truncate(uri), null, "text/plain", null, null, copiedAt, package);
        if (IsOwnedName(item.StoredName))
        {
            var mime = string.IsNullOrEmpty(item.Mime) ? "application/octet-stream" : item.Mime;
            var image = mime.StartsWith("image/", StringComparison.Ordinal);
            var name = item.FileName ?? (image ? "image" : "file");
            if (name.Length > 100) name = name[^100..];
            return new(0, image ? ClipboardKind.Image : ClipboardKind.File, name, null, mime, name, item.StoredName, copiedAt, package);
        }
        return string.IsNullOrWhiteSpace(item.Text) ? null : TextClip(item.Text, item.Html, copiedAt, package);
    }

    private static HistoryClip TextClip(string text, string? html, long copiedAt, string? sourcePackage)
    {
        var kind = ClipboardUrl.IsNetworkUrl(text.Trim()) ? ClipboardKind.Link
            : string.IsNullOrWhiteSpace(html) ? ClipboardKind.Text : ClipboardKind.Rich;
        return new(0, kind, Truncate(text), html is null ? null : Truncate(html), "text/plain", null, null, copiedAt, sourcePackage);
    }

    private static string Truncate(string text)
    {
        if (text.Length <= ClipboardLimits.MaxText) return text;
        var shortened = text[..ClipboardLimits.MaxText];
        return char.IsHighSurrogate(shortened[^1]) ? shortened[..^1] + "?" : shortened;
    }

    private string? Fingerprint(HistoryClip clip)
    {
        byte[] hash;
        if (clip.IsMedia)
        {
            var path = OwnedFile(clip.StoredName);
            if (path is null) return null;
            try
            {
                var file = new FileInfo(path);
                if (file.LinkTarget is not null || !file.Exists || file.Length is <= 0 or > ClipboardLimits.MaxMediaBytes)
                    return null;
                using var stream = file.OpenRead();
                hash = ClipboardSha256.Hash(stream);
            }
            catch (Exception ex) when (DataFile.IsFileError(ex))
            {
                Log.Warn($"クリップボードのメディアを読めませんでした ({ex.GetType().Name})");
                return null;
            }
        }
        else
        {
            var content = clip.Html is null ? clip.Text : clip.Text + "\0" + clip.Html;
            using var stream = new MemoryStream(ClipboardUtf8.GetBytes(content), writable: false);
            hash = ClipboardSha256.Hash(stream);
        }
        return clip.Kind.ToString().ToLowerInvariant() + ":" + Convert.ToHexStringLower(hash);
    }

    private static void Upsert(List<ClipboardEntry> entries, HistoryClip clip, string fingerprint, ref long nextId)
    {
        int at = entries.FindIndex(entry => entry.Fingerprint == fingerprint);
        if (at < 0)
        {
            entries.Add(new(clip with { Id = nextId++ }, fingerprint));
            return;
        }
        // エディターや貼り付け先が前の ID を保持しているため、ID と実体ファイルは使い続ける。
        var existing = entries[at].Clip;
        entries[at] = new(existing with
        {
            CreatedAtMs = clip.CreatedAtMs,
            SourcePackage = clip.SourcePackage ?? existing.SourcePackage,
        }, fingerprint);
    }

    private static int RemoveExpired(List<ClipboardEntry> entries, long now, long retention) =>
        entries.RemoveAll(entry => !entry.Clip.IsRetained(now, retention));

    private static int? ValidRetention(int? days) =>
        days is { } value && ClipboardLimits.RetentionOptions.Contains(value) ? value : null;

    private static bool IsOwnedName(string? name) => name?.Length == 36 &&
        Guid.TryParseExact(name, "D", out var uuid) && name == uuid.ToString("D");

    private string? OwnedFile(string? name)
    {
        if (!IsOwnedName(name)) return null;
        var media = new DirectoryInfo(Path.Combine(directory, MediaDirectoryName));
        return media.LinkTarget is null ? Path.Combine(media.FullName, name!) : null;
    }

    private void DeleteUnusedMedia(IEnumerable<string?> candidates)
    {
        var names = candidates.OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        if (names.Length == 0) return;
        var retained = _history!.Entries.Select(entry => entry.Clip.StoredName).ToHashSet(StringComparer.Ordinal);
        foreach (var name in names)
            if (!retained.Contains(name) && OwnedFile(name) is { } path) DeleteOwnedFile(path);
    }

    private void SweepOrphans(long now)
    {
        var media = new DirectoryInfo(Path.Combine(directory, MediaDirectoryName));
        try
        {
            if (!media.Exists || media.LinkTarget is not null) return;

            // Android が受け渡し前のファイルを書き込み中の場合がある。古い一時ファイルだけを掃除する。
            var cutoff = now - (long)TimeSpan.FromHours(1).TotalMilliseconds;
            var orphans = media.EnumerateFiles().Where(file =>
                new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds() <= cutoff).Select(file => file.Name);
            DeleteUnusedMedia(orphans);
        }
        catch (Exception ex) when (DataFile.IsFileError(ex))
        {
            Log.Warn($"クリップボードのメディアを整理できませんでした ({ex.GetType().Name})");
        }
    }

    private static void DeleteOwnedFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (DataFile.IsFileError(ex))
        {
            Log.Warn($"クリップボードの一時ファイルを削除できませんでした ({ex.GetType().Name})");
        }
    }
}
