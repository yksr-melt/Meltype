// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype.Tests;

/// <summary>Mac・Linux の入れ方を、パッケージマネージャーが置くファイルで見分ける (設定アプリの「今すぐ更新を確認」の案内)。</summary>
public static class InstallSourceTests
{
    private const string App = "/opt/meltype/";

    private static InstallSource Linux(TempDirectory root, string? path = "/usr/local/bin:/usr/bin", string app = App) =>
        InstallSources.Detect(root.Path, app, path, mac: false, linux: true);

    [Fact]
    public static void Detect_FindsTheLinuxPackageManager()
    {
        using (var root = new TempDirectory())
        {
            root.Write("var/lib/dpkg/info/meltype.list", "");
            Assert.Equal(InstallSource.Apt, Linux(root));
        }
        using (var root = new TempDirectory())
        {
            root.Write("var/lib/pacman/local/meltype-1.9.0-1/desc", "");
            Assert.Equal(InstallSource.Pacman, Linux(root));
        }
        using (var root = new TempDirectory())
        {
            // meltype-fcitx5 だけが入っていても、meltype は pacman で入れていない
            root.Write("var/lib/pacman/local/meltype-fcitx5-1.9.0-1/desc", "");
            Assert.Equal(InstallSource.Other, Linux(root));
            // dnf の rpm のデータベースは読めないので、dnf があれば dnf とみなす
            root.Write("usr/bin/dnf", "");
            Assert.Equal(InstallSource.Dnf, Linux(root));
            Assert.Equal(InstallSource.Other, Linux(root, path: null));
            // fcitx5 の Flatpak の中で動いている
            root.Write(".flatpak-info", "");
            Assert.Equal(InstallSource.Flatpak, Linux(root));
        }
        using (var root = new TempDirectory())
        {
            Assert.Equal(InstallSource.Nix, Linux(root, app: "/nix/store/abc-meltype-1.9.0/opt/meltype/"));
            Assert.Equal(InstallSource.Other, Linux(root));
        }
    }

    [Fact]
    public static void Detect_FindsHomebrewOnMac()
    {
        using var root = new TempDirectory();
        Assert.Equal(InstallSource.Other, InstallSources.Detect(root.Path, "/Library/Input Methods/Meltype.app/", null, mac: true, linux: false));
        root.Write("opt/homebrew/Caskroom/meltype/1.9.0/.metadata", "");
        Assert.Equal(InstallSource.Homebrew, InstallSources.Detect(root.Path, "/Library/Input Methods/Meltype.app/", null, mac: true, linux: false));
        // Windows はどれにも当たらない (ポータブル版はリリースのページを案内する)
        Assert.Equal(InstallSource.Other, InstallSources.Detect(root.Path, @"C:\Meltype\", null, mac: false, linux: false));
    }

    [Fact]
    public static void Guide_HasACommandForEveryPackageManager()
    {
        foreach (var source in Enum.GetValues<InstallSource>())
            Assert.Equal(source != InstallSource.Other, InstallSources.Guide(source) is { Command.Length: > 0 }, source.ToString());
    }
}
