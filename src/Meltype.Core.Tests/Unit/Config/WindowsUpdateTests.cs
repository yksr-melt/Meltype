// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Release = Meltype.Tests.FakeGitHub.FakeRelease;

namespace Meltype.Tests;

/// <summary>Windows のインストール版の更新: インストーラーのダウンロードと ready.txt。</summary>
public static class WindowsUpdateTests
{
    private static Task<UpdateResult> Download(WindowsUpdate update, FakeGitHub github, bool prerelease = false, bool wait = true) =>
        update.DownloadAsync(prerelease, wait, new HttpClient(github));

    [Fact]
    public static async Task Download_WritesTheSetupAndReadyFile()
    {
        using var directory = new TempDirectory();
        // 前の版のインストーラー・1.6.0 以前が展開した zip は片付け、インストールの記録は残す
        directory.Write("Meltype-1.8.0-setup.exe", "old");
        directory.Write("Meltype-1.7.0/Meltype.exe", "old");
        directory.Write("install.log", "log");
        var github = new FakeGitHub(new Release("v1.9.0", Assets: ["Meltype-1.9.0-setup.exe"]));
        var update = new WindowsUpdate(directory.Path, "1.8.0");

        Assert.Equal(new UpdateResult.Ready("1.9.0"), await Download(update, github));
        var setup = directory.File("Meltype-1.9.0-setup.exe");
        // 前の版の Meltype も読む形 (版 TAB インストーラーの場所)
        Assert.Equal($"1.9.0\t{setup}", File.ReadAllText(directory.File("ready.txt")));
        Assert.Equal(FakeGitHub.Content(new Uri("https://downloads.example/v1.9.0/Meltype-1.9.0-setup.exe")), File.ReadAllBytes(setup));
        Assert.Equal(["Meltype-1.9.0-setup.exe", "install.log", "ready.txt", "update.lock"], Directory.EnumerateFileSystemEntries(directory.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(("1.9.0", setup), update.Staged(allowPrerelease: false));

        // ダウンロード済みなら、もう一度ダウンロードしない
        var downloads = github.Requests.Count(u => u.Host == "downloads.example");
        Assert.Equal(new UpdateResult.Ready("1.9.0"), await Download(update, github));
        Assert.Equal(downloads, github.Requests.Count(u => u.Host == "downloads.example"));

        // 新しい版を入れたあとは、ダウンロード済みの版を使わない
        Assert.Null(new WindowsUpdate(directory.Path, "1.9.0").Staged(allowPrerelease: false));
    }

    [Fact]
    public static async Task Download_ReportsUpToDateAndMissingSetup()
    {
        using var directory = new TempDirectory();
        Assert.Equal(new UpdateResult.UpToDate(), await Download(new WindowsUpdate(directory.Path, "1.9.0"), new FakeGitHub(new Release("v1.9.0", Assets: ["Meltype-1.9.0-setup.exe"]))));
        Assert.True(await Download(new WindowsUpdate(directory.Path, "1.8.0"), new FakeGitHub(new Release("v1.9.0", Assets: ["Meltype-1.9.0-mac.zip"]))) is UpdateResult.Failed);
        Assert.False(File.Exists(directory.File("ready.txt")));
    }

    [Fact]
    public static async Task Staged_SkipsPrereleaseWhenTheSettingIsOff()
    {
        // 「プレリリース版も含める」が ON の間にダウンロードしたプレリリース版は、OFF にしたら使わない
        using var directory = new TempDirectory();
        var update = new WindowsUpdate(directory.Path, "1.9.0");
        var github = new FakeGitHub(new Release("v1.9.1-pre.1", Prerelease: true, Assets: ["Meltype-1.9.1-pre.1-setup.exe"]));
        Assert.Equal(new UpdateResult.Ready("1.9.1-pre.1"), await Download(update, github, prerelease: true));
        Assert.Equal("1.9.1-pre.1", update.Staged(allowPrerelease: true)?.Version);
        Assert.Null(update.Staged(allowPrerelease: false));
    }

    [Fact]
    public static async Task Download_RunsInOneProcessAtATime()
    {
        // Meltype.exe の定期の確認と設定アプリが同時に同じフォルダーに書かない
        using var directory = new TempDirectory();
        var update = new WindowsUpdate(directory.Path, "1.8.0");
        var github = new FakeGitHub(new Release("v1.9.0", Assets: ["Meltype-1.9.0-setup.exe"]));
        using (new FileStream(directory.File("update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(new UpdateResult.Busy(), await Download(update, github, wait: false));
        Assert.Empty(github.Requests);
        Assert.Equal(new UpdateResult.Ready("1.9.0"), await Download(update, github, wait: false));
    }

    [Fact]
    public static void ApplyStagedAtStartup_DoesNotRetryAFailedVersion()
    {
        // 前回の更新で同じ版のまま起動した (インストーラーが失敗した・Meltype IME の更新の UAC を断った) ら、繰り返さずに知らせる
        using var directory = new TempDirectory();
        var setup = directory.Write("Meltype-1.9.0-setup.exe", "setup");
        directory.Write("ready.txt", $"1.9.0\t{setup}");
        directory.Write("applying.txt", "1.9.0");
        Assert.False(new WindowsUpdate(directory.Path, "1.8.0").ApplyStagedAtStartup(enabled: true, allowPrerelease: false, out var failed));
        Assert.Equal("1.9.0", failed);
        Assert.False(File.Exists(directory.File("ready.txt")));
        Assert.False(File.Exists(directory.File("applying.txt")));

        // 更新できた (新しい版で起動した) ときは何も知らせない
        directory.Write("applying.txt", "1.9.0");
        Assert.False(new WindowsUpdate(directory.Path, "1.9.0").ApplyStagedAtStartup(enabled: true, allowPrerelease: false, out failed));
        Assert.Null(failed);
    }
}
