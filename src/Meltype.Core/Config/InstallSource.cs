// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;

namespace Meltype.Config;

/// <summary>
/// Mac・Linux の Meltype の入れ方。新しい版は Meltype が入れず、入れ方のパッケージマネージャーで更新してもらうので、
/// 設定アプリの「今すぐ更新を確認」はこれで更新のコマンドを案内する。
/// </summary>
public enum InstallSource
{
    /// <summary>ZIP・DMG・Windows のポータブル版・見分けられない入れ方。リリースのページを案内する。</summary>
    Other,
    Homebrew,
    Apt,
    Dnf,
    Pacman,
    Flatpak,
    Nix,
}

public static class InstallSources
{
    /// <summary>Homebrew の置き場所 (Apple シリコンと Intel)。</summary>
    private static readonly ImmutableArray<string> HomebrewPrefixes = ["opt/homebrew", "usr/local"];

    /// <summary>この Meltype の入れ方。</summary>
    public static InstallSource Current =>
        Detect("/", AppContext.BaseDirectory, Environment.GetEnvironmentVariable("PATH"), OperatingSystem.IsMacOS(), OperatingSystem.IsLinux());

    /// <summary>
    /// ファイルがあるかだけで見分ける (パッケージマネージャーのコマンドは実行しない)。root はファイルシステムのルート (テストでは一時フォルダー)。
    /// Linux はパッケージマネージャーのデータベースにある meltype で見分ける。dnf (rpm) のデータベースは SQLite で読めないので、
    /// apt・pacman で入れていない Linux で dnf があれば dnf とみなす (今は rpm を zip で入れる道が無い)。
    /// </summary>
    public static InstallSource Detect(string root, string appDirectory, string? path, bool mac, bool linux)
    {
        if (appDirectory.StartsWith("/nix/store/", StringComparison.Ordinal)) return InstallSource.Nix;
        if (mac)
            return HomebrewPrefixes.Any(prefix => Directory.Exists(Path.Combine(root, prefix, "Caskroom", "meltype"))) ? InstallSource.Homebrew : InstallSource.Other;
        if (!linux) return InstallSource.Other;
        // fcitx5 の Flatpak の extension は、fcitx5 の Flatpak の中で動く
        if (File.Exists(Path.Combine(root, ".flatpak-info"))) return InstallSource.Flatpak;
        if (File.Exists(Path.Combine(root, "var/lib/dpkg/info/meltype.list"))) return InstallSource.Apt;
        var pacman = Path.Combine(root, "var/lib/pacman/local");
        // pacman のデータベースは「名前-版-リリース」のフォルダー (meltype-1.9.0-1)。meltype-fcitx5 などのほかのパッケージと分けるため、名前の後は数字で始まる版だけ
        if (Directory.Exists(pacman) && Directory.EnumerateDirectories(pacman, "meltype-*").Any(d => Path.GetFileName(d)["meltype-".Length..] is [>= '0' and <= '9', ..])) return InstallSource.Pacman;
        if ((path ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).Any(dir => File.Exists(Path.Combine(root, dir.TrimStart('/'), "dnf")))) return InstallSource.Dnf;
        return InstallSource.Other;
    }

    /// <summary>入れ方の更新のコマンドと、その後にすること (無ければ null)。Other は null (リリースのページを案内する)。</summary>
    public static UpdateGuide? Guide(InstallSource source) => source switch
    {
        InstallSource.Other => null,
        InstallSource.Homebrew => new("brew upgrade --cask meltype", null),
        InstallSource.Apt => new("sudo apt update && sudo apt upgrade", null),
        InstallSource.Dnf => new("sudo dnf upgrade", null),
        InstallSource.Pacman => new("sudo pacman -Syu", null),
        InstallSource.Flatpak => new("flatpak update", null),
        InstallSource.Nix => new("nix flake update meltype", "flake.nix のあるフォルダーで実行し、NixOS (home-manager) の設定を作り直してください。"),
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };
}

/// <summary>更新のコマンド (コピーして端末で実行してもらう) と、その後にすること。</summary>
public sealed record UpdateGuide(string Command, string? After);
