// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.InteropServices;

namespace Meltype.DevTools;

/// <summary>
/// 打って変換する道具とテストが使う変換エンジンの場所。環境変数で指定したもの、無ければ tools/fetch-engines.ts が
/// native/&lt;mozc・zenzai&gt;/bin/release/&lt;native/ENGINES_RELEASE のタグ&gt;/&lt;OS&gt;/ に取り出したもの。
/// </summary>
internal static class EnginePaths
{
    private const string Missing = "node tools/fetch-engines.ts で取得するか、環境変数に場所を入れてください";

    /// <summary>Mozc の変換ヘルパー (環境変数 MELTYPE_MOZC)。</summary>
    public static string Mozc()
    {
        if (Environment.GetEnvironmentVariable("MELTYPE_MOZC") is { Length: > 0 } configured)
            return File.Exists(configured) ? configured : throw new InvalidOperationException($"MELTYPE_MOZC の Mozc の変換ヘルパーがありません: {configured}");
        var helper = Path.Combine(Fetched("mozc"), OperatingSystem.IsWindows() ? "meltype_mozc_helper.exe" : "meltype_mozc_helper");
        return File.Exists(helper) ? helper : throw new InvalidOperationException($"Mozc の変換ヘルパーがありません ({helper})。{Missing} (MELTYPE_MOZC。判定だけで打つなら --judge-only を付ける)");
    }

    /// <summary>Zenzai の llama-server と zenz のモデル (環境変数 MELTYPE_ZENZAI_SERVER と MELTYPE_ZENZAI_MODEL)。</summary>
    public static (string Server, string Model) Zenzai()
    {
        if (Environment.GetEnvironmentVariable("MELTYPE_ZENZAI_SERVER") is { Length: > 0 } server &&
            Environment.GetEnvironmentVariable("MELTYPE_ZENZAI_MODEL") is { Length: > 0 } model)
            return File.Exists(server) && File.Exists(model) ? (server, model) : throw new InvalidOperationException($"MELTYPE_ZENZAI_SERVER・MELTYPE_ZENZAI_MODEL のファイルがありません: {server}・{model}");
        var directory = Fetched("zenzai");
        var fetchedServer = Path.Combine(directory, OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server");
        var models = Directory.Exists(directory) ? Directory.GetFiles(directory, "*.gguf") : [];
        return File.Exists(fetchedServer) && models is [var fetchedModel]
            ? (fetchedServer, fetchedModel)
            : throw new InvalidOperationException($"Zenzai の llama-server かモデルがありません ({directory})。{Missing} (MELTYPE_ZENZAI_SERVER・MELTYPE_ZENZAI_MODEL)");
    }

    private static string Fetched(string engine)
    {
        var root = Repository() ?? throw new InvalidOperationException($"リポジトリ (native/ENGINES_RELEASE) が見つかりません。{Missing}");
        var tag = File.ReadAllText(Path.Combine(root, "native", "ENGINES_RELEASE")).Trim();
        return Path.Combine(root, "native", engine, "bin", "release", tag, Platform());
    }

    // tools/fetch-engines.ts の取り出す場所の名前と同じにする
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
            if (File.Exists(Path.Combine(directory.FullName, "native", "ENGINES_RELEASE"))) return directory.FullName;
        }
        return null;
    }
}
