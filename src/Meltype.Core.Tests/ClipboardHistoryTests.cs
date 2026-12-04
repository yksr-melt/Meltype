// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using Meltype.Clipboard;

namespace Meltype.Tests;

internal static class ClipboardHistoryTests
{
    private const long Now = 1_800_000_000_000;
    private const long Day = 86_400_000;
    private const string SelfPackage = "app.meltype.keyboard";
    private const string Browser = "example.browser";
    private const string Editor = "example.editor";

    [Test]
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

    [Test]
    public static void ClipboardStartsOffAndMigratesOnlyOnce()
    {
        using var fixture = new ClipboardFixture();
        Assert.Equal(ClipboardAccessState.Initializing, fixture.Store.GetState(null, true, false).Access);
        Assert.Equal(false, fixture.Copy(0, "許可前").Saved);
        var state = fixture.Store.FinishMigration(new()).State!;
        Assert.Equal(false, state.Enabled);
        Assert.Equal(false, fixture.Store.FinishMigration(new() { HasLegacyDatabase = true, HasExistingClips = true }).Migrated);
        Assert.Equal(false, fixture.Store.GetState(null, true, false).State!.Enabled);
    }

    [Test]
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
        Assert.Equal(true, migration.State!.Enabled);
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
        Assert.Equal(false, File.Exists(fixture.MediaPath(duplicate)));
    }

    [Test]
    public static void ClipboardMigrationRespectsAnExplicitToggleAndAllowsOnlyTheFirstObservedGeneration()
    {
        using var fixture = new ClipboardFixture();
        var original = fixture.Store.GetState(null, true, false).State!;
        var changed = fixture.Store.SetEnabled(false, Now).State!;
        var migrated = fixture.Store.FinishMigration(new() { HasLegacyDatabase = true, HasExistingClips = true, LegacyEnabled = true }).State!;
        Assert.Equal(false, migrated.Enabled);
        Assert.Equal(changed.Generation, migrated.Generation);
        Assert.Equal(false, fixture.Capture(original.Generation, Now, [new("初期化中")], observedEnabled: null).Saved);

        using var auto = new ClipboardFixture();
        var pending = auto.Store.GetState(null, true, false).State!;
        var result = auto.Store.FinishMigration(new() { HasLegacyDatabase = true, HasExistingClips = true }).State!;
        Assert.Equal(true, auto.Capture(pending.Generation, Now, [new("初期化中")], observedEnabled: null).Saved);
        Assert.Equal(false, auto.Copy(pending.Generation, "古い世代").Saved);
        Assert.Equal(true, auto.Copy(result.Generation, "新しい世代").Saved);
    }

    [Test]
    public static void ClipboardMigrationCanRetryAfterMediaOrSettingsWriteFailure()
    {
        using var fixture = new ClipboardFixture();
        var media = fixture.WriteMedia("画像");
        var path = fixture.MediaPath(media);
        File.Delete(path);
        var clip = new HistoryClip(8, ClipboardKind.Image, "shot", null, "image/png", "shot", media, Now);
        var request = new ClipboardRequest { HasLegacyDatabase = true, HasExistingClips = true, LegacyClips = [clip] };
        Assert.Equal(false, fixture.Store.FinishMigration(request).Migrated);
        Assert.Equal(false, fixture.Store.GetState(null, true, false).State!.LegacyMigrated);

        File.WriteAllText(path, "画像");
        var temporary = System.IO.Path.Combine(fixture.Path, "clipboard-settings.json.tmp");
        Directory.CreateDirectory(temporary);
        try
        {
            fixture.Store.FinishMigration(request);
            Assert.True(false, "完了印の保存に失敗したことを通知する");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Equal(false, fixture.Store.GetState(null, true, false).State!.LegacyMigrated);
        }

        Directory.Delete(temporary);
        var reopened = new ClipboardHistoryStore(fixture.Path);
        var retried = reopened.FinishMigration(request);
        Assert.Equal(true, retried.Migrated);
        Assert.Equal(false, retried.State!.Enabled);
        reopened.SetEnabled(true, Now);
        Assert.Equal(clip, reopened.List(Now, ClipboardFilter.Image).Clips!.Single());
    }

    [Test]
    public static void ClipboardRevocationInvalidatesQueuedCopiesAndActionsAfterReenable()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        Assert.Equal(false, fixture.Capture(generation, Now, [new("許可の直前")], copiedAt: Now - 1).Saved);
        var original = fixture.Copy(generation, "許可後").Clips![0];
        fixture.Store.SetEnabled(false, Now + 1);
        Assert.Equal(null, fixture.Store.Get(original.Id, Now + 1).Clip);
        Assert.Equal(0, fixture.Store.List(Now + 1, ClipboardFilter.All).Clips!.Length);

        var current = fixture.Enable(Now + 2);
        var staleFile = fixture.WriteMedia("旧世代");
        Assert.Equal(false, fixture.Capture(generation, Now + 2, [new(StoredName: staleFile)]).Saved);
        Assert.Equal(false, File.Exists(fixture.MediaPath(staleFile)));
        Assert.Equal(false, fixture.Store.Edit(original.Id, generation, "古い編集", Now + 2).Ok);
        Assert.Equal(false, fixture.Store.Delete(original.Id, generation, Now + 2).Ok);
        Assert.Equal(true, fixture.Copy(current, "再許可後", Now + 2).Saved);
    }

    [Test]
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
            Assert.Equal(false, fixture.Capture(generation, Now, [new("秘密")], blocked, allowed).Saved);
            Assert.Equal(false, fixture.Capture(generation, Now, [new("秘密")], noField, blocked).Saved);
        }
        Assert.Equal(false, fixture.Capture(generation, Now, [new("機密")], allowed, allowed, sensitive: true).Saved);
        Assert.Equal(false, fixture.Capture(generation, Now, [new("別の欄")], allowed, allowed with { EditorId = 11 }).Saved);
        Assert.Equal(Browser, fixture.Capture(generation, Now, [new("ページから")], noField, allowed).Clips![0].SourcePackage);
        Assert.Equal(ClipboardAccessState.OsDenied, fixture.Store.GetState(allowed, false, false).Access);
    }

    [Test]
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

    [Test]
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
        Assert.Equal(null, fixture.Store.Get(clip.Id, Now + 29 * Day + 1).Clip);
        Assert.Equal(true, File.Exists(fixture.MediaPath(media)));
        Assert.Equal(1, fixture.Store.SetRetention(1, Now + 1).PrunedCount);
        Assert.Equal(false, File.Exists(fixture.MediaPath(media)));
        Assert.Equal(false, File.Exists(fixture.MediaPath(orphan)));
        Assert.Equal(true, File.Exists(fixture.MediaPath(staging)));
    }

    [Test]
    public static void ClipboardRefusesPathTraversalAndRetainsOwnedMediaOnDuplicate()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        string invalid = "../other";
        string outside = System.IO.Path.Combine(fixture.Path, "other");
        File.WriteAllText(outside, "外部ファイル");
        Assert.Equal(false, fixture.Capture(generation, Now, [new(StoredName: invalid)]).Saved);
        Assert.Equal("外部ファイル", File.ReadAllText(outside));

        string first = fixture.WriteMedia("同じファイル");
        string second = fixture.WriteMedia("同じファイル");
        var existing = fixture.Capture(generation, Now, [new(StoredName: first)]).Clips![0];
        var duplicate = fixture.Capture(generation, Now + 1, [new(StoredName: second)]).Clips![0];
        Assert.Equal(existing.Id, duplicate.Id);
        Assert.Equal(first, duplicate.StoredName);
        Assert.Equal(true, File.Exists(fixture.MediaPath(first)));
        Assert.Equal(false, File.Exists(fixture.MediaPath(second)));
        Assert.Equal(true, fixture.Store.Delete(existing.Id, generation, Now + 1).Ok);
        Assert.Equal(false, File.Exists(fixture.MediaPath(first)));
    }

    [Test]
    public static void ClipboardRejectsDuplicateEditsButCleanLinkCanUpdateTheCleanCopy()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        const string clean = "https://example.com/記事";
        var original = fixture.Copy(generation, clean, Now).Clips![0];
        var tracking = fixture.Capture(generation, Now + 1, [new(clean + "?utm=1#top")],
            new(PackageName: Browser), new(PackageName: Browser)).Clips![0];
        Assert.Equal(true, tracking.CanCleanUrl);
        Assert.Equal(false, fixture.Store.Edit(tracking.Id, generation, clean, Now + 1).Ok);

        var result = fixture.Store.CleanLink(tracking.Id, generation, Now + 2);
        Assert.Equal(true, result.Ok);
        Assert.Equal(clean, result.NormalizedText);
        Assert.Equal(Browser, result.SourcePackage);
        Assert.Equal(2, result.Clips!.Length);
        Assert.Equal(original.Id, result.Clips[0].Id);
        Assert.Equal(Browser, result.Clips[0].SourcePackage);
        Assert.Equal(Now + 2, result.Clips[0].CreatedAtMs);
        Assert.Equal(true, fixture.Store.Get(tracking.Id, Now + 2).Clip!.CanCleanUrl);
    }

    [Test]
    public static void ClipboardTracksInternalEditorAndExternalSameTextCopies()
    {
        using var fixture = new ClipboardFixture();
        var generation = fixture.Enable();
        var target = new ClipboardField(PackageName: Editor);
        var ownEditor = new ClipboardField(PackageName: SelfPackage);
        fixture.Store.Source.RegisterInternalCopy("internal", Browser);
        Assert.Equal(Editor, fixture.Capture(generation, Now, [new("同じ本文")], target, target).Clips![0].SourcePackage);
        Assert.Equal(Browser, fixture.Capture(generation, Now + 1, [new("同じ本文")], target, target, token: "internal").Clips![0].SourcePackage);
        Assert.Equal(false, fixture.Capture(generation, Now + 2, [new("同じ本文")], target, target, token: "internal").Saved);
        Assert.Equal(Editor, fixture.Capture(generation, Now + 3, [new("同じ本文")], target, target).Clips![0].SourcePackage);

        fixture.Store.Source.EnterEditor(Browser);
        Assert.Equal(Browser, fixture.Capture(generation, Now + 4, [new("編集中")], ownEditor, ownEditor).Clips![0].SourcePackage);
        fixture.Store.Source.LeaveEditor();
        Assert.Equal(null, fixture.Capture(generation, Now + 5, [new("設定内", ProviderPackage: Editor)], ownEditor, ownEditor).Clips![0].SourcePackage);
        Assert.Equal(null, fixture.Capture(generation, Now + 6, [new("自アプリ提供", ProviderPackage: SelfPackage)]).Clips![0].SourcePackage);
        Assert.Equal(Browser, fixture.Capture(generation, Now + 7, [new("別アプリ提供", ProviderPackage: Browser)]).Clips![0].SourcePackage);
    }

    [Test]
    public static void ClipboardChecksLinkPreviewUrlsAndParsesMetadata()
    {
        Assert.Equal(true, ClipboardUrl.IsSafePreviewHttpsUrl("https://example.com:8443/記事"));
        foreach (var url in new[]
        {
            "https://localhost", "https://localhost.", "https://foo.local.", "https://foo.internal",
            "https://127.0.0.1", "https://127.1", "https://2130706433", "https://[::1]",
            "http://example.com", "https://user@example.com", "https://@example.com", "https://intranet",
        }) Assert.Equal(false, ClipboardUrl.IsSafePreviewHttpsUrl(url), url);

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

    [Test]
    public static void ClipboardScreenshotChecksAgeSourceAndDuplicates()
    {
        Assert.Equal(true, ClipboardPolicy.IsScreenshotEligible("スクリーンショット1.png", "", 4, 3, Now - 10, Now - 60, Now));
        Assert.Equal(true, ClipboardPolicy.IsScreenshotEligible("image.png", "Pictures/Screenshots/", 4, 3, Now, Now, Now));
        Assert.Equal(false, ClipboardPolicy.IsScreenshotEligible("Screenshot.png", "", 4, 4, Now, Now, Now));
        Assert.Equal(false, ClipboardPolicy.IsScreenshotEligible("Screenshot.png", "", 4, 3, Now - 1, Now, Now));
        Assert.Equal(false, ClipboardPolicy.IsScreenshotEligible("Screenshot.png", "", 4, 3, Now - 120_001, 0, Now));
        Assert.Equal(false, ClipboardPolicy.IsScreenshotEligible("Screenshot.png", "", 4, 3, Now + 1, 0, Now));
        Assert.Equal(false, ClipboardPolicy.IsScreenshotEligible("portrait.jpg", "DCIM/Camera/", 4, 3, Now, 0, Now));
    }

    [Test]
    public static void ClipboardKeepsBrokenJsonAndContinuesWithNewData()
    {
        using var fixture = new ClipboardFixture();
        string settingsPath = System.IO.Path.Combine(fixture.Path, "clipboard-settings.json");
        string historyPath = System.IO.Path.Combine(fixture.Path, "clipboard-history.json");
        File.WriteAllText(settingsPath, "{");
        File.WriteAllText(historyPath, "{");
        Assert.Equal(null, fixture.Store.GetState(null, true, false).State!.Enabled);
        var generation = fixture.Enable();
        Assert.Equal(true, fixture.Copy(generation, "復旧").Saved);
        Assert.Equal("{", File.ReadAllText(settingsPath + ".broken"));
        Assert.Equal("{", File.ReadAllText(historyPath + ".broken"));
        Assert.Equal("復旧", new ClipboardHistoryStore(fixture.Path).List(Now, ClipboardFilter.Text).Clips![0].Text);
    }

    [Test]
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
            Assert.True(false, "保存が失敗すると通知する");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Equal("保存済み", File.ReadAllText(fixture.MediaPath(name)));
            Assert.Equal(clip, new ClipboardHistoryStore(fixture.Path).Get(clip.Id, Now).Clip);
        }
    }

    [Test]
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
        Assert.Equal(true, fixture.Copy(generation, "最後").Saved);
        var reopened = new ClipboardHistoryStore(fixture.Path);
        var clips = reopened.List(Now, ClipboardFilter.All).Clips!;
        Assert.Equal(1, clips.Count(clip => clip.Text == "最後"));
        Assert.Equal(true, clips.Count(clip => clip.Text == "同じコピー") <= 1);
        Assert.Equal(generation, reopened.GetState(null, true, false).State!.Generation);
    }

    [Test]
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

    [Test]
    public static void ClipboardDoesNotRecoverConsentFromCurrentHistoryOrStaleLegacyPreferences()
    {
        foreach (var hasLegacyDatabase in new[] { false, true })
        {
            using var fixture = new ClipboardFixture();
            fixture.Store.FinishMigration(new());
            Assert.Equal(true, fixture.Copy(fixture.Enable(), "許可中の履歴").Saved);
            fixture.Store.SetEnabled(false, Now);
            var settings = System.IO.Path.Combine(fixture.Path, "clipboard-settings.json");
            if (hasLegacyDatabase) File.WriteAllText(settings, "{");
            else File.Delete(settings);

            var reopened = new ClipboardHistoryStore(fixture.Path);
            var recovered = reopened.FinishMigration(new() { HasLegacyDatabase = hasLegacyDatabase, LegacyEnabled = true }).State!;
            Assert.Equal(false, recovered.Enabled);
            Assert.Equal(0, reopened.List(Now, ClipboardFilter.All).Clips!.Length);
            reopened.SetEnabled(true, Now);
            Assert.Equal("許可中の履歴", reopened.List(Now, ClipboardFilter.All).Clips!.Single().Text);
        }

        using var fresh = new ClipboardFixture();
        var newInstall = fresh.Store.FinishMigration(new() { LegacyEnabled = true, LegacyRetentionDays = 14 }).State!;
        Assert.Equal(false, newInstall.Enabled);
        Assert.Equal(30, newInstall.RetentionDays);

        using var emptied = new ClipboardFixture();
        var generation = emptied.Enable();
        var previous = emptied.Copy(generation, "削除済みの履歴").Clips!.Single();
        Assert.Equal(true, emptied.Store.Delete(previous.Id, generation, Now).Ok);
        emptied.Store.SetEnabled(false, Now);
        File.Delete(System.IO.Path.Combine(emptied.Path, "clipboard-settings.json"));
        Assert.Equal(false, new ClipboardHistoryStore(emptied.Path).FinishMigration(new()
        {
            HasLegacyDatabase = true, LegacyEnabled = true,
        }).State!.Enabled);
    }

    [Test]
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
            Assert.Equal(false, revoke.Wait(TimeSpan.FromMilliseconds(100)));
        }
        finally
        {
            resumeRename.Set();
            capture.GetAwaiter().GetResult();
            revoke?.GetAwaiter().GetResult();
        }
        Assert.Equal(true, capture.Result.Saved);
        Assert.Equal(false, store.GetState(null, true, false).State!.Enabled);
        Assert.Equal(false, store.Capture(new()
        {
            ObservedGeneration = generation, ObservedEnabled = true,
            NowMs = Now, Items = [new("解除が先のコピー")],
        }).Saved);
        store.SetEnabled(true, Now);
        Assert.Equal("先に保存したコピー", store.List(Now, ClipboardFilter.All).Clips!.Single().Text);
    }

    [Test]
    public static void ClipboardChecksEveryResolvedAddressBeforeLinkPreviewRequests()
    {
        foreach (var address in new[]
        {
            "127.0.0.1", "0.0.0.0", "10.2.3.4", "192.168.0.1", "172.31.0.1", "100.64.0.1",
            "169.254.169.254", "198.18.0.1", "192.0.0.1", "224.0.0.1", "255.255.255.255",
            "::", "::1", "::ffff:127.0.0.1", "fc00::1", "fe80::1", "2001:db8::1", "2002::1", "not-an-address",
        }) Assert.Equal(false, ClipboardUrl.IsPublicPreviewAddress(address));
        Assert.Equal(true, ClipboardUrl.IsPublicPreviewAddress("1.1.1.1"));
        Assert.Equal(true, ClipboardUrl.IsPublicPreviewAddress("2606:4700:4700::1111"));

        using var fixture = new ClipboardFixture();
        using var mixed = JsonDocument.Parse(ClipboardRequests.Handle(fixture.Path,
            """{"op":"checkLinkAddresses","addresses":["1.1.1.1","100.64.0.1"]}"""));
        Assert.Equal(false, mixed.RootElement.GetProperty("safe").GetBoolean());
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
