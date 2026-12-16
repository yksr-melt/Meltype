// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.InteropServices;

namespace Meltype.DevTools;

/// <summary>
/// 打って変換する道具が使う mozc_server の場所。環境変数 MELTYPE_MOZC、無ければ tools/fetch-mozc.ts が
/// native/mozc/bin/release/&lt;native/mozc/MOZC_RELEASE のタグ&gt;/&lt;OS&gt;/ に取り出したもの。
/// </summary>
internal static class MozcServerPath
{
    public static string Find()
    {
        if (Environment.GetEnvironmentVariable("MELTYPE_MOZC") is { Length: > 0 } configured)
            return File.Exists(configured) ? configured : throw new InvalidOperationException($"MELTYPE_MOZC の mozc_server がありません: {configured}");
        var mozc = Repository() is { } root ? Path.Combine(root, "native", "mozc") : null;
        var server = mozc is null ? null : Path.Combine(mozc, "bin", "release", File.ReadAllText(Path.Combine(mozc, "MOZC_RELEASE")).Trim(), Platform(),
            OperatingSystem.IsWindows() ? "mozc_server.exe" : "mozc_server");
        return server is not null && File.Exists(server) ? server
            : throw new InvalidOperationException("mozc_server がありません。node tools/fetch-mozc.ts で取得するか、MELTYPE_MOZC に場所を入れてください (判定だけで打つなら --judge-only を付ける)");
    }

    // tools/fetch-mozc.ts の取り出す場所の名前と同じにする
    private static string Platform() => RuntimeInformation.OSArchitecture switch
    {
        _ when OperatingSystem.IsWindows() => "windows",
        _ when OperatingSystem.IsMacOS() => "mac",
        Architecture.Arm64 => "linux-arm64",
        _ => "linux",
    };

    // dotnet run・dotnet test の実行ファイルは src/<プロジェクト>/bin/ の下にあるので、そこから上にたどる
    private static string? Repository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "native", "mozc", "MOZC_RELEASE"))) return directory.FullName;
        }
        return null;
    }
}
