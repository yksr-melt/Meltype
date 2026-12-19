// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.IO.Hashing;
using System.Text.Json;
using Meltype.Config;
using Meltype.Diagnostics;

namespace Meltype.ClipboardHistory;

internal sealed class ClipboardHistoryStore(string directory, Action? beforeHistoryReplace = null)
{
    private const string HistoryFileName = "clipboard-history.json";
    private const string MediaDirectoryName = "clipboard-media";
    private readonly SettingsFile _config = new(Path.Combine(directory, "config.json"));
    private readonly string _runtimePath = Path.Combine(directory, "clipboard-state.json");
    private readonly Lock _historyLock = new();
    // 世代の更新と履歴の最終的な置換は同じロックに通す。メディアの読み取り中でも解除できる。
    private readonly Lock _stateLock = new();
    private ClipboardRuntimeState? _runtime;
    private ClipboardHistoryData? _history;

    public ClipboardSourceTracker Source { get; } = new();

    public ClipboardResponse GetState(ClipboardField? field, bool osAllowed, bool securityDenied)
    {
        var state = State();
        return new(State: state, Access: ClipboardPolicy.ResolveAccessState(state.Enabled, osAllowed, securityDenied),
            CanObserveCopy: ClipboardPolicy.CanObserveCopy(state.Enabled, field));
    }

    public ClipboardResponse SetEnabled(bool enabled, long now)
    {
        lock (_stateLock)
        {
            var runtime = Runtime();
            if (_config.Current.ClipboardHistoryEnabled == enabled) return new(State: State(), Changed: false);
            var next = runtime with { Generation = runtime.Generation + 1, EnabledAtMs = enabled ? now : 0 };
            // 途中で終了しても、許可を与えるのは新しい世代を保存した後、解除するのはその前。
            if (enabled) SaveRuntime(next);
            _config.Edit(config =>
            {
                var changed = config.Clone();
                changed.ClipboardHistoryEnabled = enabled;
                return changed;
            });
            if (!enabled) SaveRuntime(next);
            return new(State: State(), Changed: true);
        }
    }

    public ClipboardResponse SetRetention(int days, long now)
    {
        if (!Settings.ClipboardRetentionOptions.Contains(days))
            return new(State: State(), Error: "保存期間が選択肢にありません。");

        lock (_stateLock)
        {
            Runtime();
            _config.Edit(config =>
            {
                var changed = config.Clone();
                changed.ClipboardRetentionDays = days;
                return changed;
            });
        }
        int pruned = Prune(now);
        return new(State: State(), PrunedCount: pruned);
    }

    public ClipboardResponse Capture(Capture request)
    {
        long now = request.Time;
        long copiedAt = ClipboardPolicy.NormalizeCopiedAt(request.CopiedAtMs, now);
        bool CanWrite() => ClipboardPolicy.AllowsCopy(State(), request.ObservedGeneration, request.ObservedEnabled, copiedAt);
        lock (_historyLock)
        {
            // 履歴を読めなければ一時ファイルを保持する。既存の履歴が参照している可能性がある。
            var history = History();
            try
            {
                if (request.IsSensitive || !request.OsAllowed || request.SecurityDenied ||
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
                    var mediaHash = clip.IsMedia ? MediaHash(clip) : null;
                    if (clip.IsMedia && mediaHash is null)
                    {
                        // 実体を読めなかった場合も OS からテキストが渡っていれば記録できる。
                        clip = MakeClip(item with { StoredName = null }, self, source, copiedAt);
                        if (clip is null) continue;
                    }
                    Upsert(entries, clip, mediaHash, ref nextId);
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
        lock (_historyLock) return VisibleResponse(now, filter);
    }

    public ClipboardResponse Get(long id, long now)
    {
        lock (_historyLock)
        {
            var state = State();
            var clip = state.Enabled ? FindClip(id) : null;
            return new(State: state, Clip: clip?.IsRetained(now, state.RetentionMs) == true ? clip : null);
        }
    }

    public ClipboardResponse Edit(long id, long generation, string text, long now) =>
        ChangeClip(id, generation, now, text, cleanLink: false);

    public ClipboardResponse CleanLink(long id, long generation, long now) =>
        ChangeClip(id, generation, now, text: null, cleanLink: true);

    private ClipboardResponse ChangeClip(long id, long generation, long now, string? text, bool cleanLink)
    {
        lock (_historyLock)
        {
            var history = History();
            var previous = FindClip(id);
            if (previous is null || previous.IsMedia || !ClipboardPolicy.AllowsAction(State(), generation, previous, now))
                return new(State: State(), Ok: false);

            var value = cleanLink && previous.CanCleanUrl ? ClipboardUrl.StripParameters(previous.Text) : text;
            if (string.IsNullOrWhiteSpace(value)) return new(State: State(), Ok: false);

            var replacement = TextClip(value, html: null, previous.CreatedAtMs, previous.SourcePackage) with { Id = id };
            var entries = history.Entries.ToList();
            int duplicate = entries.FindIndex(entry => entry.Clip.Id != id && SameContent(entry, replacement, null));
            if (duplicate >= 0)
            {
                if (!cleanLink) return new(State: State(), Ok: false, Error: "同じ内容がすでにあります。");
                // 整理後のリンクが既にある場合は、元の行を残し整理済みの行を再コピーとして更新する。
                var existing = entries[duplicate].Clip;
                replacement = existing with { CreatedAtMs = now, SourcePackage = previous.SourcePackage ?? existing.SourcePackage };
                entries[duplicate] = new(replacement);
                RemoveExpired(entries, now, State().RetentionMs);
            }
            else
            {
                entries[entries.FindIndex(entry => entry.Clip.Id == id)] = new(replacement);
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
        lock (_stateLock)
        {
            if (!State().Enabled) return new(Ok: false);
            // 貼り付けは既に成功している。ディスクに書けないときもこのプロセスでは再表示しない。
            _runtime = Runtime() with { ConsumedCopyToken = HistoryClip.CopyToken(id, createdAt) };
            WriteRuntime(_runtime);
            return new(Ok: true);
        }
    }

    private ClipboardState State()
    {
        lock (_stateLock)
        {
            var runtime = Runtime();
            var config = _config.Current;
            return new(config.ClipboardHistoryEnabled, runtime.Generation, runtime.EnabledAtMs, config.ClipboardRetentionDays);
        }
    }

    // _stateLock の中で呼ぶ。移行途中で終了しても、旧ファイルから同じ組を再度保存できる。
    private ClipboardRuntimeState Runtime()
    {
        if (_runtime is not null) return _runtime;
        var legacyPath = Path.Combine(directory, "clipboard-settings.json");
        if (File.Exists(legacyPath))
        {
            var legacy = new LegacyClipboardSettings();
            if (DataFile.Load(legacyPath, "クリップボードの旧設定", json =>
                legacy = JsonSerializer.Deserialize(json, ClipboardJsonContext.Default.LegacyClipboardSettings)
                    ?? throw new InvalidDataException("設定がありません。")) == DataFileRead.Unreadable)
                throw new IOException("クリップボードの旧設定を読めませんでした。");
            var migrated = new ClipboardRuntimeState(legacy.Generation, legacy.EnabledAtMs, legacy.ConsumedCopyToken);
            WriteRuntime(migrated);
            _config.Edit(config =>
            {
                var changed = config.Clone();
                changed.ClipboardHistoryEnabled = legacy.Enabled;
                changed.ClipboardRetentionDays = legacy.RetentionDays ?? Settings.DefaultClipboardRetentionDays;
                return changed;
            });
            File.Delete(legacyPath);
            return _runtime = migrated;
        }

        var state = new ClipboardRuntimeState();
        if (DataFile.Load(_runtimePath, "クリップボードの状態", json =>
            state = JsonSerializer.Deserialize(json, ClipboardJsonContext.Default.ClipboardRuntimeState)
                ?? throw new InvalidDataException("状態がありません。")) == DataFileRead.Unreadable)
            throw new IOException("クリップボードの状態を読めませんでした。");
        return _runtime = state;
    }

    private void SaveRuntime(ClipboardRuntimeState state)
    {
        WriteRuntime(state);
        _runtime = state;
    }

    private void WriteRuntime(ClipboardRuntimeState state) =>
        DataFile.Write(_runtimePath, temporary =>
        {
            using var stream = File.Create(temporary);
            JsonSerializer.Serialize(stream, state, ClipboardJsonContext.Default.ClipboardRuntimeState);
        });

    private ClipboardHistoryData History()
    {
        if (_history is not null) return _history;
        var history = new ClipboardHistoryData(1, []);
        if (DataFile.Load(Path.Combine(directory, HistoryFileName), "クリップボード履歴", content =>
            {
                var loaded = JsonSerializer.Deserialize(content, ClipboardJsonContext.Default.ClipboardHistoryData);
                if (loaded is null || loaded.NextId < 1 ||
                    loaded.Entries.Any(entry => entry?.Clip is not { } clip ||
                        !Enum.IsDefined(clip.Kind) || clip.Id < 1 || clip.Id >= loaded.NextId ||
                        (clip.IsMedia ? !IsOwnedName(clip.StoredName) : clip.StoredName is not null)) ||
                    loaded.Entries.Select(entry => entry.Clip.Id).Distinct().Count() != loaded.Entries.Length)
                    throw new InvalidDataException("クリップボード履歴の形式が正しくありません。");
                // 旧版の SHA-256 は比較できないため、以前のメディアだけ実体から読み直す。
                history = loaded with
                {
                    Entries = loaded.Entries.Select(entry =>
                    entry.Clip.IsMedia && entry.MediaHash is null ? entry with { MediaHash = MediaHash(entry.Clip) } : entry).ToArray()
                };
            }) == DataFileRead.Unreadable)
            throw new IOException("クリップボード履歴を読めませんでした。");
        return _history = history;
    }

    private bool Commit(ClipboardHistoryData updated, Func<bool>? canWrite = null)
    {
        var path = Path.Combine(directory, HistoryFileName);
        try
        {
            if (!DataFile.Write(path, temporary =>
            {
                using var stream = File.Create(temporary);
                JsonSerializer.Serialize(stream, updated, ClipboardJsonContext.Default.ClipboardHistoryData);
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
        if (!state.Enabled) return new(State: state, Clips: []);
        var clips = History().Entries.Select(entry => entry.Clip)
            .Where(clip => clip.IsRetained(now, state.RetentionMs) && MatchesFilter(clip.Kind, filter))
            .OrderByDescending(clip => clip.CreatedAtMs).ThenByDescending(clip => clip.Id).ToArray();
        lock (_stateLock)
        {
            // 旧メディアの読み込みや並べ替えの間にも許可を解除できる。
            var current = State();
            if (current.Generation != state.Generation || !current.Enabled) return new(State: current, Clips: []);
            var latest = clips.FirstOrDefault();
            return new(State: state, Clips: clips, PillExpiresAtMs: ClipboardPolicy.PillExpiry(latest, now, Runtime().ConsumedCopyToken));
        }
    }

    private HistoryClip? FindClip(long id) => Array.Find(History().Entries, entry => entry.Clip.Id == id)?.Clip;

    private static bool MatchesFilter(ClipboardKind kind, ClipboardFilter filter) => filter switch
    {
        ClipboardFilter.Text => kind == ClipboardKind.Text,
        ClipboardFilter.Link => kind == ClipboardKind.Link,
        ClipboardFilter.Rich => kind == ClipboardKind.Rich,
        ClipboardFilter.Image => kind == ClipboardKind.Image,
        _ => true,
    };

    private static HistoryClip? MakeClip(ClipboardCaptureItem item, string self, ClipboardSource source, long copiedAt)
    {
        var package = source.PackageName ?? (source.PreserveExisting ? null : ClipboardSourceTracker.ExternalPackage(item.ProviderPackage, self));
        if (item.Uri is { } uri && ClipboardUrl.IsNetworkUrl(uri))
            return new(0, ClipboardKind.Link, Truncate(uri), null, "text/plain", null, null, copiedAt, package);
        // 取り込んだ実体は型を問わず記録する。画像の型でなければ、貼り付けられるかは入力欄が mime で決める。
        if (IsOwnedName(item.StoredName))
        {
            // 入力欄が宣言する型と照合するので小文字にそろえる。
            var mime = string.IsNullOrWhiteSpace(item.Mime) ? "application/octet-stream" : item.Mime.Trim().ToLowerInvariant();
            var image = mime.StartsWith("image/", StringComparison.Ordinal);
            var name = string.IsNullOrWhiteSpace(item.FileName) ? (image ? "image" : "file") : item.FileName;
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

    private string? MediaHash(HistoryClip clip)
    {
        var path = OwnedFile(clip.StoredName);
        if (path is null) return null;
        try
        {
            var file = new FileInfo(path);
            if (file.LinkTarget is not null || !file.Exists || file.Length is <= 0 or > ClipboardLimits.MaxMediaBytes)
                return null;
            using var stream = file.OpenRead();
            var hash = new XxHash128();
            hash.Append(stream);
            return Convert.ToHexStringLower(hash.GetCurrentHash());
        }
        catch (Exception ex) when (DataFile.IsFileError(ex))
        {
            Log.Warn($"クリップボードのメディアを読めませんでした ({ex.GetType().Name})");
            return null;
        }
    }

    private static bool SameContent(ClipboardEntry entry, HistoryClip clip, string? mediaHash) =>
        entry.Clip.Kind == clip.Kind && (clip.IsMedia ? entry.MediaHash == mediaHash
            : entry.Clip.Text == clip.Text && entry.Clip.Html == clip.Html);

    private static void Upsert(List<ClipboardEntry> entries, HistoryClip clip, string? mediaHash, ref long nextId)
    {
        int at = entries.FindIndex(entry => SameContent(entry, clip, mediaHash));
        if (at < 0)
        {
            entries.Add(new(clip with { Id = nextId++ }, mediaHash));
            return;
        }
        // エディターや貼り付け先が前の ID を保持しているため、ID と実体ファイルは使い続ける。
        var existing = entries[at].Clip;
        entries[at] = new(existing with
        {
            CreatedAtMs = clip.CreatedAtMs,
            SourcePackage = clip.SourcePackage ?? existing.SourcePackage,
        }, mediaHash);
    }

    private static int RemoveExpired(List<ClipboardEntry> entries, long now, long retention) =>
        entries.RemoveAll(entry => !entry.Clip.IsRetained(now, retention));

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
