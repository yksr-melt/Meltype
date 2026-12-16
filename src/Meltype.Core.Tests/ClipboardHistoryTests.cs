// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using Meltype.ClipboardHistory;

namespace Meltype.Tests;

public static class ClipboardHistoryTests
{
    private const long Now = 1_800_000_000_000;
    private const long Day = 86_400_000;
    private const string SelfPackage = "app.meltype.keyboard";
    private const string Browser = "example.browser";
    private const string Editor = "example.editor";

    [Fact]
    public static void ClipboardStartsOffAndIgnoresCopiesUntilEnabled()
    {
        using var fixture = new ClipboardFixture();
        var state = fixture.Store.GetState(null, true, false);
        Assert.Equal(ClipboardAccessState.AppDisabled, state.Access);
        Assert.False(state.State!.Enabled);
        Assert.False(state.CanObserveCopy);
        Assert.False(fixture.Copy(0, "許可前").Saved);
        Assert.False(fixture.Capture(0, Now, [new("許可前")], observedEnabled: false).Saved);
        Assert.Empty(fixture.Store.List(Now, ClipboardFilter.All).Clips!);
    }

    [Fact]
    public static void ClipboardRevocationInvalidatesQueuedCopiesAndActionsAfterReenable()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        Assert.False(fixture.Capture(generation, Now, [new("許可の直前")], copiedAt: Now - 1).Saved);
        var original = fixture.Copy(generation, "許可後").Clips![0];
        fixture.Store.SetEnabled(false, Now + 1);
        Assert.Null(fixture.Store.Get(original.Id, Now + 1).Clip);
        Assert.Empty(fixture.Store.List(Now + 1, ClipboardFilter.All).Clips!);

        var current = fixture.Enable(Now + 2);
        var staleFile = fixture.WriteMedia("旧世代");
        Assert.False(fixture.Capture(generation, Now + 2, [new(StoredName: staleFile, Mime: "image/png")]).Saved);
        Assert.False(File.Exists(fixture.MediaPath(staleFile)));
        Assert.False(fixture.Store.Edit(original.Id, generation, "古い編集", Now + 2).Ok);
        Assert.False(fixture.Store.Delete(original.Id, generation, Now + 2).Ok);
        Assert.True(fixture.Copy(current, "再許可後", Now + 2).Saved);
    }

    [Fact]
    public static void ClipboardProtectsPasswordPrivateAndSensitiveCopiesAndTracksNoFieldSource()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        var allowed = new ClipboardField(PackageName: Editor, EditorId: 10);
        var noField = new ClipboardField(IsNoField: true, PackageName: Browser);
        var password = new ClipboardField(IsPassword: true);
        var privateNoField = new ClipboardField(IsNoField: true, IsPrivate: true);
        foreach (var blocked in new[] { password, privateNoField })
        {
            Assert.False(fixture.Capture(generation, Now, [new("秘密")], blocked, allowed).Saved);
            Assert.False(fixture.Capture(generation, Now, [new("秘密")], noField, blocked).Saved);
        }
        Assert.False(fixture.Capture(generation, Now, [new("機密")], allowed, allowed, sensitive: true).Saved);
        Assert.False(fixture.Capture(generation, Now, [new("別の欄")], allowed, allowed with { EditorId = 11 }).Saved);
        Assert.Equal(Browser, fixture.Capture(generation, Now, [new("ページから")], noField, allowed).Clips![0].SourcePackage);
        Assert.Equal(ClipboardAccessState.OsDenied, fixture.Store.GetState(allowed, false, false).Access);
    }

    [Fact]
    public static void ClipboardKeepsOriginalTimestampAndLimitsItems()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable(Now - Day);
        var items = Enumerable.Range(1, 10).Select(i => new ClipboardCaptureItem($"番号 {i}")).ToArray();
        var result = fixture.Capture(generation, Now, items, copiedAt: Now - 400_000);
        Assert.Equal(8, result.Clips!.Length);
        Assert.Equal(Now - 400_000, result.Clips[0].CreatedAtMs);
        Assert.Equal("番号 8", result.Clips[0].Text);
        Assert.Equal(Now, fixture.Capture(generation, Now, [new("未来の時刻")], copiedAt: Now + 1).Clips![0].CreatedAtMs);
    }

    [Fact]
    public static void ClipboardExpiresAtTheRetentionBoundaryAndPrunesOwnedAndOrphanMedia()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable(Now - 3 * Day);
        string media = fixture.WriteMedia("期限切れになる画像");
        string orphan = fixture.WriteMedia("孤立した画像");
        string staging = fixture.WriteMedia("受け渡し前の画像");
        File.SetLastWriteTimeUtc(fixture.MediaPath(orphan), DateTimeOffset.FromUnixTimeMilliseconds(Now - Day).UtcDateTime);
        File.SetLastWriteTimeUtc(fixture.MediaPath(staging), DateTimeOffset.FromUnixTimeMilliseconds(Now).UtcDateTime);
        var clip = fixture.Capture(generation, Now, [new(StoredName: media, Mime: "image/png")], copiedAt: Now - Day).Clips![0];
        Assert.Equal(clip, fixture.Store.Get(clip.Id, Now + 29 * Day).Clip);
        Assert.Null(fixture.Store.Get(clip.Id, Now + 29 * Day + 1).Clip);
        Assert.True(File.Exists(fixture.MediaPath(media)));
        Assert.Equal(1, fixture.Store.SetRetention(1, Now + 1).PrunedCount);
        Assert.False(File.Exists(fixture.MediaPath(media)));
        Assert.False(File.Exists(fixture.MediaPath(orphan)));
        Assert.True(File.Exists(fixture.MediaPath(staging)));
    }

    [Fact]
    public static void ClipboardRefusesPathTraversalAndRetainsOwnedMediaOnDuplicate()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        string invalid = "../other";
        string outside = System.IO.Path.Combine(fixture.Path, "other");
        File.WriteAllText(outside, "外部ファイル");
        Assert.False(fixture.Capture(generation, Now, [new(StoredName: invalid, Mime: "image/png")]).Saved);
        Assert.Equal("外部ファイル", File.ReadAllText(outside));

        string first = fixture.WriteMedia("同じ画像");
        string second = fixture.WriteMedia("同じ画像");
        var existing = fixture.Capture(generation, Now, [new(StoredName: first, Mime: "image/png")]).Clips![0];
        var duplicate = fixture.Capture(generation, Now + 1, [new(StoredName: second, Mime: "image/png")]).Clips![0];
        Assert.Equal(existing.Id, duplicate.Id);
        Assert.Equal(first, duplicate.StoredName);
        Assert.True(File.Exists(fixture.MediaPath(first)));
        Assert.False(File.Exists(fixture.MediaPath(second)));
        Assert.True(fixture.Store.Delete(existing.Id, generation, Now + 1).Ok);
        Assert.False(File.Exists(fixture.MediaPath(first)));
    }

    [Fact]
    public static void ClipboardRecognizesLegacyMediaWhenItIsCopiedAgain()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        var name = fixture.WriteMedia("旧形式の画像");
        var original = fixture.Capture(generation, Now, [new(StoredName: name, Mime: "image/png")]).Clips![0];
        var path = System.IO.Path.Combine(fixture.Path, "clipboard-history.json");
        var history = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var entry = history["clips"]![0]!.AsObject();
        entry.Remove("mediaHash");
        entry["fingerprint"] = "image:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(fixture.MediaPath(name))));
        File.WriteAllText(path, history.ToJsonString());

        var store = new ClipboardHistoryStore(fixture.Path);
        var duplicate = fixture.WriteMedia("旧形式の画像");
        var result = store.Capture(new()
        {
            ObservedGeneration = generation, ObservedEnabled = true, NowMs = Now + 1,
            Items = [new(StoredName: duplicate, Mime: "image/png")],
        });
        Assert.Equal(original with { CreatedAtMs = Now + 1 }, Assert.Single(result.Clips!));
        Assert.False(File.Exists(fixture.MediaPath(duplicate)));
    }

    [Fact]
    public static void ClipboardRecordsNonImageMediaOnlyUnderAll()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        string upper = fixture.WriteMedia("大文字の型");
        var image = fixture.Capture(generation, Now, [new(StoredName: upper, Mime: " IMAGE/PNG ", FileName: " ")]).Clips![0];
        Assert.Equal((ClipboardKind.Image, "image/png", "image"), (image.Kind, image.Mime, image.FileName));

        string pdf = fixture.WriteMedia("%PDF-1.7");
        var file = fixture.Capture(generation, Now + 1, [new(Text: "a.pdf", StoredName: pdf, Mime: "application/pdf", FileName: "a.pdf")]).Clips![0];
        Assert.Equal(ClipboardKind.File, file.Kind);
        Assert.True(file.IsMedia);
        Assert.Equal(("application/pdf", "a.pdf", pdf), (file.Mime, file.Text, file.StoredName));
        string untyped = fixture.WriteMedia("型のない実体");
        var unknown = fixture.Capture(generation, Now + 2, [new(StoredName: untyped, Mime: " ")]).Clips![0];
        Assert.Equal((ClipboardKind.File, "application/octet-stream", "file"), (unknown.Kind, unknown.Mime, unknown.Text));

        Assert.Equal(3, fixture.Store.List(Now + 2, ClipboardFilter.All).Clips!.Length);
        Assert.Equal([image.Id], fixture.Store.List(Now + 2, ClipboardFilter.Image).Clips!.Select(clip => clip.Id));
        Assert.Equal(file.Id, fixture.Store.Get(file.Id, Now + 2).Clip!.Id);
        Assert.False(fixture.Store.Edit(file.Id, generation, "編集", Now + 2).Ok);

        Assert.True(fixture.Store.Delete(unknown.Id, generation, Now + 2).Ok);
        Assert.False(File.Exists(fixture.MediaPath(untyped)));
        Assert.Equal(2, fixture.Store.SetRetention(1, Now + 2 * Day).PrunedCount);
        Assert.False(File.Exists(fixture.MediaPath(pdf)));
    }

    [Fact]
    public static void ClipboardRejectsDuplicateEditsButCleanLinkCanUpdateTheCleanCopy()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        const string clean = "https://example.com/記事";
        var original = fixture.Copy(generation, clean, Now).Clips![0];
        var tracking = fixture.Capture(generation, Now + 1, [new(clean + "?utm=1#top")],
            new(PackageName: Browser), new(PackageName: Browser)).Clips![0];
        Assert.True(tracking.CanCleanUrl);
        Assert.Equal("https://example.com/p", ClipboardUrl.StripParameters("https://example.com/p#top?q=x"));
        Assert.False(fixture.Store.Edit(tracking.Id, generation, clean, Now + 1).Ok);

        var result = fixture.Store.CleanLink(tracking.Id, generation, Now + 2);
        Assert.True(result.Ok);
        Assert.Equal(clean, result.NormalizedText);
        Assert.Equal(Browser, result.SourcePackage);
        Assert.Equal(2, result.Clips!.Length);
        Assert.Equal(original.Id, result.Clips[0].Id);
        Assert.Equal(Browser, result.Clips[0].SourcePackage);
        Assert.Equal(Now + 2, result.Clips[0].CreatedAtMs);
        Assert.True(fixture.Store.Get(tracking.Id, Now + 2).Clip!.CanCleanUrl);
    }

    [Fact]
    public static void ClipboardTracksInternalEditorAndExternalSameTextCopies()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        var target = new ClipboardField(PackageName: Editor);
        var ownEditor = new ClipboardField(PackageName: SelfPackage);
        fixture.Store.Source.RegisterInternalCopy("internal", Browser);
        Assert.Equal(Editor, fixture.Capture(generation, Now, [new("同じ本文")], target, target).Clips![0].SourcePackage);
        Assert.Equal(Browser, fixture.Capture(generation, Now + 1, [new("同じ本文")], target, target, token: "internal").Clips![0].SourcePackage);
        Assert.False(fixture.Capture(generation, Now + 2, [new("同じ本文")], target, target, token: "internal").Saved);
        Assert.Equal(Editor, fixture.Capture(generation, Now + 3, [new("同じ本文")], target, target).Clips![0].SourcePackage);

        fixture.Store.Source.EnterEditor(Browser);
        Assert.Equal(Browser, fixture.Capture(generation, Now + 4, [new("編集中")], ownEditor, ownEditor).Clips![0].SourcePackage);
        fixture.Store.Source.LeaveEditor();
        Assert.Null(fixture.Capture(generation, Now + 5, [new("設定内", ProviderPackage: Editor)], ownEditor, ownEditor).Clips![0].SourcePackage);
        Assert.Null(fixture.Capture(generation, Now + 6, [new("自アプリ提供", ProviderPackage: SelfPackage)]).Clips![0].SourcePackage);
        Assert.Equal(Browser, fixture.Capture(generation, Now + 7, [new("別アプリ提供", ProviderPackage: Browser)]).Clips![0].SourcePackage);
    }

    [Fact]
    public static void ClipboardKeepsBrokenJsonAndContinuesWithNewData()
    {
        using var fixture = new ClipboardFixture();
        string settingsPath = System.IO.Path.Combine(fixture.Path, "clipboard-settings.json");
        string historyPath = System.IO.Path.Combine(fixture.Path, "clipboard-history.json");
        File.WriteAllText(settingsPath, "{");
        File.WriteAllText(historyPath, "{");
        Assert.False(fixture.Store.GetState(null, true, false).State!.Enabled);
        var generation = fixture.Enable();
        Assert.True(fixture.Copy(generation, "復旧").Saved);
        Assert.Equal("{", File.ReadAllText(settingsPath + ".broken"));
        Assert.Equal("{", File.ReadAllText(historyPath + ".broken"));
        Assert.Equal("復旧", new ClipboardHistoryStore(fixture.Path).List(Now, ClipboardFilter.Text).Clips![0].Text);
    }

    [Fact]
    public static void ClipboardFailedWriteLeavesExistingMediaReadable()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        string name = fixture.WriteMedia("保存済み");
        var clip = fixture.Capture(generation, Now, [new(StoredName: name, Mime: "image/png")]).Clips![0];
        string temporary = System.IO.Path.Combine(fixture.Path, "clipboard-history.json.tmp");
        Directory.CreateDirectory(temporary);
        try
        {
            fixture.Store.Delete(clip.Id, generation, Now);
            Assert.Fail("保存が失敗すると通知する");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Equal("保存済み", File.ReadAllText(fixture.MediaPath(name)));
            Assert.Equal(clip, new ClipboardHistoryStore(fixture.Path).Get(clip.Id, Now).Clip);
        }
    }

    [Fact]
    public static void ClipboardAllowsConcurrentReadsWritesAndToggles()
    {
        using var fixture = new ClipboardFixture();
        var seed = fixture.Copy(fixture.Enable(), "最初").Clips![0];
        Parallel.For(0, 48, i =>
        {
            if (i % 3 == 0) fixture.Store.SetEnabled(i % 2 == 0, Now);
            else if (i % 3 == 1) fixture.Store.Get(seed.Id, Now);
            else
            {
                var state = fixture.Store.GetState(null, true, false).State!;
                fixture.Copy(state.Generation, "同じコピー");
            }
        });
        var generation = fixture.Enable();
        Assert.True(fixture.Copy(generation, "最後").Saved);
        var reopened = new ClipboardHistoryStore(fixture.Path);
        var clips = reopened.List(Now, ClipboardFilter.All).Clips!;
        Assert.Equal(1, clips.Count(clip => clip.Text == "最後"));
        Assert.True(clips.Count(clip => clip.Text == "同じコピー") <= 1);
        Assert.Equal(generation, reopened.GetState(null, true, false).State!.Generation);
    }

    [Fact]
    public static void ClipboardRequestsUseOneDirectoryAndPersistPillConsumption()
    {
        using var fixture = new ClipboardFixture();
        var directory = fixture.Path;
        var requests = new ClipboardRequests();
        using var enabled = JsonDocument.Parse(requests.Handle(directory, """{"op":"setEnabled","enabled":true,"nowMs":1800000000000}"""));
        Assert.Equal(1L, enabled.RootElement.GetProperty("state").GetProperty("generation").GetInt64());
        using var capture = JsonDocument.Parse(requests.Handle(directory + System.IO.Path.DirectorySeparatorChar, """
            {"op":"capture","observedGeneration":1,"observedEnabled":true,"nowMs":1800000000000,
             "items":[{"text":"記事","html":"<b>記事</b>"}]}
            """));
        Assert.Equal("rich", capture.RootElement.GetProperty("clips")[0].GetProperty("kind").GetString());
        using var pill = JsonDocument.Parse(requests.Handle(directory, """{"op":"consumePill","id":1,"createdAtMs":1800000000000}"""));
        Assert.True(pill.RootElement.GetProperty("ok").GetBoolean());
        var reopened = new ClipboardHistoryStore(directory);
        Assert.Null(reopened.List(Now, ClipboardFilter.All).PillExpiresAtMs);
        fixture.Copy(1, "記事", Now + 1);
        Assert.NotNull(new ClipboardHistoryStore(directory).List(Now + 1, ClipboardFilter.All).PillExpiresAtMs);
    }

    [Fact]
    public static void PillExpiresExactlyFiveMinutesAfterCopyAndCanReturnOnRecopy()
    {
        using var fixture = new ClipboardFixture();
        long generation = fixture.Enable();
        const long expiry = Now + 300_000;
        var result = fixture.Copy(generation, "同じコピー");
        Assert.Equal(expiry, result.PillExpiresAtMs);
        Assert.Equal(expiry, fixture.Store.List(expiry - 1, ClipboardFilter.All).PillExpiresAtMs);
        Assert.Null(fixture.Store.List(expiry, ClipboardFilter.All).PillExpiresAtMs);
        Assert.Null(fixture.Store.List(Now - 1, ClipboardFilter.All).PillExpiresAtMs);
        fixture.Store.ConsumePill(result.Clips![0].Id, Now);
        Assert.Null(fixture.Store.List(Now + 1, ClipboardFilter.All).PillExpiresAtMs);
        Assert.Equal(expiry + 1, fixture.Copy(generation, "同じコピー", Now + 1).PillExpiresAtMs);
    }

    [Fact]
    public static void ClipboardMigratesSettingsAndPreservesOtherConfiguration()
    {
        using var fixture = new ClipboardFixture();
        var legacy = System.IO.Path.Combine(fixture.Path, "clipboard-settings.json");
        var config = System.IO.Path.Combine(fixture.Path, "config.json");
        File.WriteAllText(legacy, """{"enabled":true,"generation":7,"enabledAtMs":42,"retentionDays":14,"consumedCopyToken":"1:1800000000000"}""");
        new Meltype.Config.Settings { LiveConversion = false }.Save(config);
        var state = fixture.Store.GetState(null, true, false).State!;
        Assert.Equal((true, 7L, 42L, 14), (state.Enabled, state.Generation, state.EnabledAtMs, state.RetentionDays));
        Assert.False(File.Exists(legacy));
        Assert.Null(fixture.Copy(7, "消費済みと同じコピー").PillExpiresAtMs);
        var saved = Meltype.Config.Settings.Load(config);
        Assert.True(saved.ClipboardHistoryEnabled);
        Assert.False(saved.LiveConversion);
        Assert.Equal(14, saved.ClipboardRetentionDays);
        Assert.DoesNotContain("consumedCopyToken", File.ReadAllText(config), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("""{"op":"setEnabled"}""")]
    [InlineData("""{"op":"get"}""")]
    [InlineData("""{"op":"edit","id":1,"text":"世代なし"}""")]
    [InlineData("""{"op":"consumePill","id":1}""")]
    [InlineData("""{"op":"unknown"}""")]
    [InlineData("""{}""")]
    public static void IncompleteClipboardRequestsReturnAnError(string message)
    {
        using var fixture = new ClipboardFixture();
        using var result = JsonDocument.Parse(new ClipboardRequests().Handle(fixture.Path, message));
        Assert.NotNull(result.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public static void ClipboardStaysOffWhenSettingsAreMissingOrBrokenEvenWithExistingHistory()
    {
        foreach (var corrupt in new[] { false, true })
        {
            using var fixture = new ClipboardFixture();
            Assert.True(fixture.Copy(fixture.Enable(), "許可中の履歴").Saved);
            fixture.Store.SetEnabled(false, Now);
            var settings = System.IO.Path.Combine(fixture.Path, "config.json");
            if (corrupt) File.WriteAllText(settings, "{");
            else File.Delete(settings);

            var reopened = new ClipboardHistoryStore(fixture.Path);
            Assert.False(reopened.GetState(null, true, false).State!.Enabled);
            Assert.Empty(reopened.List(Now, ClipboardFilter.All).Clips!);
            reopened.SetEnabled(true, Now);
            Assert.Equal("許可中の履歴", reopened.List(Now, ClipboardFilter.All).Clips!.Single().Text);
        }
    }

    [Fact]
    public static void ClipboardPermissionRevocationAndHistoryRenameAreOrdered()
    {
        using var directory = new ClipboardFixture();
        using var atRename = new ManualResetEventSlim();
        using var resumeRename = new ManualResetEventSlim();
        using var revoking = new ManualResetEventSlim();
        var store = new ClipboardHistoryStore(directory.Path, () =>
        {
            atRename.Set();
            Assert.True(resumeRename.Wait(TimeSpan.FromSeconds(10)), "保存を再開できる");
        });
        var generation = store.SetEnabled(true, Now).State!.Generation;
        var capture = Task.Run(() => store.Capture(new()
        {
            ObservedGeneration = generation, ObservedEnabled = true,
            NowMs = Now, Items = [new("先に保存したコピー")],
        }));
        Task<ClipboardResponse>? revoke = null;
        try
        {
            Assert.True(atRename.Wait(TimeSpan.FromSeconds(10)), "保存が置換まで進む");
            revoke = Task.Run(() =>
            {
                revoking.Set();
                return store.SetEnabled(false, Now);
            });
            Assert.True(revoking.Wait(TimeSpan.FromSeconds(10)), "解除が開始する");
            Assert.False(revoke.Wait(TimeSpan.FromMilliseconds(100)));
        }
        finally
        {
            resumeRename.Set();
            capture.GetAwaiter().GetResult();
            revoke?.GetAwaiter().GetResult();
        }
        Assert.True(capture.Result.Saved);
        Assert.False(store.GetState(null, true, false).State!.Enabled);
        Assert.False(store.Capture(new()
        {
            ObservedGeneration = generation, ObservedEnabled = true,
            NowMs = Now, Items = [new("解除が先のコピー")],
        }).Saved);
        store.SetEnabled(true, Now);
        Assert.Equal("先に保存したコピー", store.List(Now, ClipboardFilter.All).Clips!.Single().Text);
    }

    private sealed class ClipboardFixture : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("meltype-clipboard-").FullName;
        public ClipboardHistoryStore Store { get; }

        public ClipboardFixture() => Store = new(Path);

        public long Enable(long now = Now) => Store.SetEnabled(true, now).State!.Generation;

        public ClipboardResponse Copy(long generation, string text, long now = Now) => Capture(generation, now, [new(text)]);

        public ClipboardResponse Capture(long generation, long now, ClipboardCaptureItem[] items,
            ClipboardField? atCopy = null, ClipboardField? current = null, bool sensitive = false,
            long? copiedAt = null, bool observedEnabled = true, string? token = null) =>
            Store.Capture(new()
            {
                NowMs = now,
                ObservedGeneration = generation,
                ObservedEnabled = observedEnabled,
                CopiedAtMs = copiedAt ?? now,
                SelfPackage = SelfPackage,
                FieldAtCopy = atCopy,
                FieldNow = current,
                IsSensitive = sensitive,
                InternalToken = token,
                Items = items,
            });

        public string WriteMedia(string content)
        {
            string name = Guid.NewGuid().ToString("D");
            string file = MediaPath(name);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
            return name;
        }

        public string MediaPath(string name) => System.IO.Path.Combine(Path, "clipboard-media", name);

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
