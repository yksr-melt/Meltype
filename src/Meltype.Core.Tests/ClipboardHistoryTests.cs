// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using Meltype.Clipboard;

namespace Meltype.Tests;

public static class ClipboardHistoryTests
{
    private const long Now = 1_800_000_000_000;
    private const long Day = 86_400_000;
    private const string SelfPackage = "app.meltype.keyboard";
    private const string Browser = "example.browser";
    private const string Editor = "example.editor";

    [Fact]
    public static void ClipboardFingerprintMatchesSha256AroundEveryPaddingBoundary()
    {
        // 既存履歴のハッシュ形式を維持する。末尾の長さが同じブロックに収まる境界も照合する。
        foreach (int size in new[] { 0, 1, 55, 56, 63, 64, 65, 119, 120, 128, 4097 })
        {
            byte[] bytes = Enumerable.Range(0, size).Select(i => (byte)(i % 251)).ToArray();
            using var stream = new MemoryStream(bytes);
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),
                Convert.ToHexString(ClipboardSha256.Hash(stream)));
        }
    }

    [Fact]
    public static void ClipboardStartsOffAndMigratesOnlyOnce()
    {
        using var fixture = new ClipboardFixture();
        Assert.Equal(ClipboardAccessState.Initializing, fixture.Store.GetState(null, true, false).Access);
        Assert.False(fixture.Copy(0, "許可前").Saved);
        var state = fixture.Store.FinishMigration(new()).State!;
        Assert.False(state.Enabled);
        Assert.False(fixture.Store.FinishMigration(new() { HasLegacyDatabase = true, HasExistingClips = true }).Migrated);
        Assert.False(fixture.Store.GetState(null, true, false).State!.Enabled);
    }

    [Fact]
    public static void ClipboardMigratesV1AndV2AndKeepsCopyTokensAndIds()
    {
        using var fixture = new ClipboardFixture();
        var text = new HistoryClip(3, ClipboardKind.Text, "メモ", null, "text/plain", null, null, Now);
        var media = fixture.WriteMedia("画像");
        var image = new HistoryClip(9, ClipboardKind.Image, "shot", null, "image/png", "shot", media, Now, Browser);
        var migration = fixture.Store.FinishMigration(new()
        {
            HasLegacyDatabase = true,
            HasExistingClips = true,
            LegacyRetentionDays = 14,
            LegacyConsumedCopyToken = "9:1800000000000",
            LegacyClips = [text, image],
        });
        Assert.Equal(2, migration.ImportedCount);
        Assert.True(migration.State!.Enabled);
        Assert.Equal(14, migration.State.RetentionDays);
        Assert.Equal("9:1800000000000", migration.State.ConsumedCopyToken);
        var reopened = new ClipboardHistoryStore(fixture.Path);
        Assert.Equal(text, reopened.Get(3, Now).Clip);
        Assert.Equal(image, reopened.Get(9, Now).Clip);

        // 旧版のテキスト・画像と同じ内容は、同じ ID にまとめる。
        Assert.Equal(3L, fixture.Copy(migration.State.Generation, "メモ", Now + 1).Clips![0].Id);
        var duplicate = fixture.WriteMedia("画像");
        Assert.Equal(9L, fixture.Capture(migration.State.Generation, Now + 2,
            [new(Mime: "image/png", StoredName: duplicate)]).Clips![0].Id);
        Assert.False(File.Exists(fixture.MediaPath(duplicate)));
    }

    [Fact]
    public static void ClipboardMigrationRespectsAnExplicitToggleAndAllowsOnlyTheFirstObservedGeneration()
    {
        using var fixture = new ClipboardFixture();
        var original = fixture.Store.GetState(null, true, false).State!;
        var changed = fixture.Store.SetEnabled(false, Now).State!;
        var migrated = fixture.Store.FinishMigration(new() { HasLegacyDatabase = true, HasExistingClips = true, LegacyEnabled = true }).State!;
        Assert.False(migrated.Enabled);
        Assert.Equal(changed.Generation, migrated.Generation);
        Assert.False(fixture.Capture(original.Generation, Now, [new("初期化中")], observedEnabled: null).Saved);

        using var auto = new ClipboardFixture();
        var pending = auto.Store.GetState(null, true, false).State!;
        var result = auto.Store.FinishMigration(new() { HasLegacyDatabase = true, HasExistingClips = true }).State!;
        Assert.True(auto.Capture(pending.Generation, Now, [new("初期化中")], observedEnabled: null).Saved);
        Assert.False(auto.Copy(pending.Generation, "古い世代").Saved);
        Assert.True(auto.Copy(result.Generation, "新しい世代").Saved);
    }

    [Fact]
    public static void ClipboardMigrationCanRetryAfterMediaOrSettingsWriteFailure()
    {
        using var fixture = new ClipboardFixture();
        var media = fixture.WriteMedia("画像");
        var path = fixture.MediaPath(media);
        File.Delete(path);
        var clip = new HistoryClip(8, ClipboardKind.Image, "shot", null, "image/png", "shot", media, Now);
        var request = new ClipboardRequest { HasLegacyDatabase = true, HasExistingClips = true, LegacyClips = [clip] };
        Assert.False(fixture.Store.FinishMigration(request).Migrated);
        Assert.False(fixture.Store.GetState(null, true, false).State!.LegacyMigrated);

        File.WriteAllText(path, "画像");
        var temporary = System.IO.Path.Combine(fixture.Path, "clipboard-settings.json.tmp");
        Directory.CreateDirectory(temporary);
        try
        {
            fixture.Store.FinishMigration(request);
            Assert.Fail("移行設定の保存に失敗したことを通知する");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.False(fixture.Store.GetState(null, true, false).State!.LegacyMigrated);
        }

        Directory.Delete(temporary);
        var reopened = new ClipboardHistoryStore(fixture.Path);
        var retried = reopened.FinishMigration(request);
        Assert.True(retried.Migrated);
        Assert.True(retried.State!.Enabled);
        Assert.Equal(clip, reopened.List(Now, ClipboardFilter.Image).Clips!.Single());
    }

    [Fact]
    public static void ClipboardMigrationResumesAfterHistoryWasSaved()
    {
        foreach (var legacyEnabled in new[] { true, false })
        {
            using var fixture = new ClipboardFixture();
            // 履歴の置換後、完了印を保存できずに終了した場合を再現する。
            var temporary = System.IO.Path.Combine(fixture.Path, "clipboard-settings.json.tmp");
            var store = new ClipboardHistoryStore(fixture.Path, () => Directory.CreateDirectory(temporary));
            var clip = new HistoryClip(8, ClipboardKind.Text, "旧版のメモ", null, "text/plain", null, null, Now);
            var request = new ClipboardRequest
            {
                HasLegacyDatabase = true, LegacyEnabled = legacyEnabled, HasExistingClips = true,
                LegacyClips = [clip], LegacyRetentionDays = 14, LegacyConsumedCopyToken = clip.CopyToken(),
            };
            try
            {
                store.FinishMigration(request);
                Assert.Fail("完了印の保存に失敗したことを通知する");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Assert.False(store.GetState(null, true, false).State!.LegacyMigrated);
            }
            Directory.Delete(temporary);

            var reopened = new ClipboardHistoryStore(fixture.Path);
            Assert.Null(reopened.GetState(null, true, false).State!.Enabled);
            var retried = reopened.FinishMigration(request);
            Assert.Equal(0, retried.ImportedCount);
            Assert.Equal(legacyEnabled, retried.State!.Enabled);
            Assert.Equal(14, retried.State.RetentionDays);
            Assert.Equal(clip.CopyToken(), retried.State.ConsumedCopyToken);
            Assert.True(retried.State.LegacyMigrated);
            if (!legacyEnabled) reopened.SetEnabled(true, Now);
            Assert.Equal(clip, reopened.List(Now, ClipboardFilter.All).Clips!.Single());
        }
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
        Assert.False(fixture.Capture(generation, Now + 2, [new(StoredName: staleFile)]).Saved);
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
        Assert.False(fixture.Capture(generation, Now, [new(StoredName: invalid)]).Saved);
        Assert.Equal("外部ファイル", File.ReadAllText(outside));

        string first = fixture.WriteMedia("同じファイル");
        string second = fixture.WriteMedia("同じファイル");
        var existing = fixture.Capture(generation, Now, [new(StoredName: first)]).Clips![0];
        var duplicate = fixture.Capture(generation, Now + 1, [new(StoredName: second)]).Clips![0];
        Assert.Equal(existing.Id, duplicate.Id);
        Assert.Equal(first, duplicate.StoredName);
        Assert.True(File.Exists(fixture.MediaPath(first)));
        Assert.False(File.Exists(fixture.MediaPath(second)));
        Assert.True(fixture.Store.Delete(existing.Id, generation, Now + 1).Ok);
        Assert.False(File.Exists(fixture.MediaPath(first)));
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
    public static void ClipboardChecksLinkPreviewUrlsAndParsesMetadata()
    {
        Assert.True(ClipboardUrl.IsSafePreviewHttpsUrl("https://example.com:8443/記事"));
        foreach (var url in new[]
        {
            "https://localhost", "https://localhost.", "https://foo.local.", "https://foo.internal",
            "https://127.0.0.1", "https://127.1", "https://2130706433", "https://[::1]",
            "http://example.com", "https://user@example.com", "https://@example.com", "https://intranet",
        }) Assert.False(ClipboardUrl.IsSafePreviewHttpsUrl(url), url);

        var metadata = ClipboardUrl.ParseHtml("""
            <!-- <meta property="og:title" content="コメント"> -->
            <title>通常のタイトル</title>
            <meta CONTENT="  山 &gt; 海 &amp; &#x1f30a; " NAME="twitter:title">
            <meta property='og:image:url' content='/shot?a=1&amp;b=2'>
            """);
        Assert.Equal("山 > 海 & 🌊", metadata.Title);
        Assert.Equal("/shot?a=1&b=2", metadata.ImageUrl);
        Assert.Equal("日本語 & 空", ClipboardUrl.ParseHtml("<title>日本語\n &amp; 空</title>").Title);
        Assert.Equal(160, ClipboardUrl.ParseHtml("<title>" + new string('あ', 200) + "</title>").Title!.Length);
        Assert.Equal("https://example.com/p", ClipboardUrl.StripParameters("https://example.com/p#top?q=x"));
    }

    [Fact]
    public static void ClipboardScreenshotChecksAgeSourceAndDuplicates()
    {
        Assert.True(ClipboardPolicy.IsScreenshotEligible("スクリーンショット1.png", "", 4, 3, Now - 10, Now - 60, Now));
        Assert.True(ClipboardPolicy.IsScreenshotEligible("image.png", "Pictures/Screenshots/", 4, 3, Now, Now, Now));
        Assert.False(ClipboardPolicy.IsScreenshotEligible("Screenshot.png", "", 4, 4, Now, Now, Now));
        Assert.False(ClipboardPolicy.IsScreenshotEligible("Screenshot.png", "", 4, 3, Now - 1, Now, Now));
        Assert.False(ClipboardPolicy.IsScreenshotEligible("Screenshot.png", "", 4, 3, Now - 120_001, 0, Now));
        Assert.False(ClipboardPolicy.IsScreenshotEligible("Screenshot.png", "", 4, 3, Now + 1, 0, Now));
        Assert.False(ClipboardPolicy.IsScreenshotEligible("portrait.jpg", "DCIM/Camera/", 4, 3, Now, 0, Now));
    }

    [Fact]
    public static void ClipboardKeepsBrokenJsonAndContinuesWithNewData()
    {
        using var fixture = new ClipboardFixture();
        string settingsPath = System.IO.Path.Combine(fixture.Path, "clipboard-settings.json");
        string historyPath = System.IO.Path.Combine(fixture.Path, "clipboard-history.json");
        File.WriteAllText(settingsPath, "{");
        File.WriteAllText(historyPath, "{");
        Assert.Null(fixture.Store.GetState(null, true, false).State!.Enabled);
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
        var clip = fixture.Capture(generation, Now, [new(StoredName: name)]).Clips![0];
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
        using var enabled = JsonDocument.Parse(ClipboardRequests.Handle(directory, """{"op":"setEnabled","enabled":true,"nowMs":1800000000000}"""));
        Assert.Equal(1L, enabled.RootElement.GetProperty("state").GetProperty("generation").GetInt64());
        using var capture = JsonDocument.Parse(ClipboardRequests.Handle(directory + System.IO.Path.DirectorySeparatorChar, """
            {"op":"capture","observedGeneration":1,"observedEnabled":true,"nowMs":1800000000000,
             "items":[{"text":"記事","html":"<b>記事</b>"}]}
            """));
        Assert.Equal("rich", capture.RootElement.GetProperty("clips")[0].GetProperty("kind").GetString());
        using var pill = JsonDocument.Parse(ClipboardRequests.Handle(directory, """{"op":"consumePill","id":1,"createdAtMs":1800000000000}"""));
        Assert.Equal("1:1800000000000", pill.RootElement.GetProperty("consumedCopyToken").GetString());
        Assert.Equal("1:1800000000000", new ClipboardHistoryStore(directory).GetState(null, true, false).State!.ConsumedCopyToken);
    }

    [Fact]
    public static void ClipboardDoesNotRecoverConsentFromCurrentHistoryOrStaleLegacyPreferences()
    {
        foreach (var hasLegacyDatabase in new[] { false, true })
        {
            using var fixture = new ClipboardFixture();
            fixture.Store.FinishMigration(new());
            Assert.True(fixture.Copy(fixture.Enable(), "許可中の履歴").Saved);
            fixture.Store.SetEnabled(false, Now);
            var settings = System.IO.Path.Combine(fixture.Path, "clipboard-settings.json");
            if (hasLegacyDatabase) File.WriteAllText(settings, "{");
            else File.Delete(settings);

            var reopened = new ClipboardHistoryStore(fixture.Path);
            var recovered = reopened.FinishMigration(new() { HasLegacyDatabase = hasLegacyDatabase, LegacyEnabled = true }).State!;
            Assert.False(recovered.Enabled);
            Assert.Empty(reopened.List(Now, ClipboardFilter.All).Clips!);
            reopened.SetEnabled(true, Now);
            Assert.Equal("許可中の履歴", reopened.List(Now, ClipboardFilter.All).Clips!.Single().Text);
        }

        using var fresh = new ClipboardFixture();
        var newInstall = fresh.Store.FinishMigration(new() { LegacyEnabled = true, LegacyRetentionDays = 14 }).State!;
        Assert.False(newInstall.Enabled);
        Assert.Equal(30, newInstall.RetentionDays);

        using var emptied = new ClipboardFixture();
        var generation = emptied.Enable();
        var previous = emptied.Copy(generation, "削除済みの履歴").Clips!.Single();
        Assert.True(emptied.Store.Delete(previous.Id, generation, Now).Ok);
        emptied.Store.SetEnabled(false, Now);
        File.Delete(System.IO.Path.Combine(emptied.Path, "clipboard-settings.json"));
        Assert.False(new ClipboardHistoryStore(emptied.Path).FinishMigration(new()
        {
            HasLegacyDatabase = true, LegacyEnabled = true,
        }).State!.Enabled);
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

    [Fact]
    public static void ClipboardChecksEveryResolvedAddressBeforeLinkPreviewRequests()
    {
        foreach (var address in new[]
        {
            "127.0.0.1", "0.0.0.0", "10.2.3.4", "192.168.0.1", "172.31.0.1", "100.64.0.1",
            "169.254.169.254", "198.18.0.1", "192.0.0.1", "224.0.0.1", "255.255.255.255",
            "::", "::1", "::ffff:127.0.0.1", "fc00::1", "fe80::1", "2001:db8::1", "2002::1", "not-an-address",
        }) Assert.False(ClipboardUrl.IsPublicPreviewAddress(address));
        Assert.True(ClipboardUrl.IsPublicPreviewAddress("1.1.1.1"));
        Assert.True(ClipboardUrl.IsPublicPreviewAddress("2606:4700:4700::1111"));

        using var fixture = new ClipboardFixture();
        using var mixed = JsonDocument.Parse(ClipboardRequests.Handle(fixture.Path,
            """{"op":"checkLinkAddresses","addresses":["1.1.1.1","100.64.0.1"]}"""));
        Assert.False(mixed.RootElement.GetProperty("safe").GetBoolean());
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
            long? copiedAt = null, bool? observedEnabled = true, string? token = null) =>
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
