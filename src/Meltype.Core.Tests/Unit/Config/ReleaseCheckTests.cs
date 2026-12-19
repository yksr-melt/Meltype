// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Net;
using Meltype.Config;
using Release = Meltype.Tests.FakeGitHub.FakeRelease;

namespace Meltype.Tests;

/// <summary>GitHub のリリースから、今の版より新しい版を選ぶ (設定アプリの「今すぐ更新を確認」と Windows の自動更新)。</summary>
public static class ReleaseCheckTests
{
    private static FakeGitHub GitHub() => new(
    [
        new("v1.9.0", Assets: ["Meltype-1.9.0-setup.exe", "Meltype-1.9.0-mac.zip"]),
        new("v1.9.1-pre.2", Prerelease: true, Assets: ["Meltype-1.9.1-pre.2-setup.exe"]),
        // 下書きと、版として読めないタグは選ばない
        new("v2.0.0", Draft: true, Assets: ["Meltype-2.0.0-setup.exe"]),
        new("nightly", Prerelease: true, Assets: ["Meltype-nightly-setup.exe"]),
        new("v1.8.0", Assets: ["Meltype-1.8.0-setup.exe"]),
    ]);

    private static Task<Config.Release?> Find(FakeGitHub github, string current, bool prerelease) =>
        ReleaseCheck.FindNewerAsync(current, prerelease, new HttpClient(github));

    [Fact]
    public static async Task FindNewer_ChoosesTheLatestRelease()
    {
        var github = GitHub();
        var release = await Find(github, "1.8.0", prerelease: false);
        Assert.Equal(new Config.Release("1.9.0", new Uri("https://downloads.example/v1.9.0/Meltype-1.9.0-setup.exe")), release);
        Assert.Equal("/repos/meltype/Meltype/releases/latest", github.Requests.Single().AbsolutePath);

        Assert.Null(await Find(github, "1.9.0", prerelease: false));
        Assert.Null(await Find(github, "1.10.0", prerelease: false));
        Assert.Equal("1.9.0", (await Find(github, "1.9.0-pre.3", prerelease: false))?.Version, "プレリリース版からは同じ数字の正式版に上げる");
    }

    [Fact]
    public static async Task FindNewer_WithPrerelease_ChoosesTheNewestVersion()
    {
        var github = GitHub();
        Assert.Equal("1.9.1-pre.2", (await Find(github, "1.9.0", prerelease: true))?.Version);
        Assert.Null(await Find(github, "1.9.1-pre.2", prerelease: true));
        Assert.Null(await Find(github, "1.9.1", prerelease: true));
    }

    [Fact]
    public static async Task FindNewer_UsesOnlyTheSetupOfTheSameVersion()
    {
        // タグの版と違う版のインストーラーは入れない
        var github = new FakeGitHub(new Release("v1.9.0", Assets: ["Meltype-1.8.9-setup.exe", "meltype-1.9.0-setup.exe"]));
        Assert.Equal(new Config.Release("1.9.0", null), await Find(github, "1.8.0", prerelease: false));
    }

    [Fact]
    public static async Task FindNewer_FailsWhenGitHubDoesNotAnswer()
    {
        var github = GitHub();
        github.Status = HttpStatusCode.Forbidden;
        await Assert.ThrowsAsync<HttpRequestException>(() => Find(github, "1.8.0", prerelease: false));
    }
}
