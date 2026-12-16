// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text;
using Meltype.Diagnostics;

namespace Meltype.Tests;

public static class LogFileTests
{
    [Fact]
    public static void Flush_PreservesPairsAndReplacesIsolatedSurrogates()
    {
        using var directory = new TempDirectory();
        var path = directory.File("meltype.log");
        using var file = new LogFile(path);
        Log.Info("正常なサロゲートペア: \U0001F9E0");
        Log.Info("孤立サロゲート: A\uD83EB\uDDE0C");
        Log.Info("同じバッチの後続ログ");
        file.Flush();

        var lines = File.ReadAllLines(path, new UTF8Encoding(false, throwOnInvalidBytes: true));
        Assert.True(lines.Any(line => line.EndsWith("正常なサロゲートペア: \U0001F9E0", StringComparison.Ordinal)), "正常な補助平面文字を保つ");
        Assert.True(lines.Any(line => line.EndsWith("孤立サロゲート: A\uFFFDB\uFFFDC", StringComparison.Ordinal)), "孤立した上位・下位サロゲートを置換する");
        Assert.True(lines.Any(line => line.EndsWith("同じバッチの後続ログ", StringComparison.Ordinal)), "同じバッチの後続ログも残す");
    }

    [Fact]
    public static void Flush_IoFailureKeepsMemoryLogAndLaterWritesSucceed()
    {
        using var directory = new TempDirectory();
        // ログの親ディレクトリをファイルで塞ぐと、実行ユーザーの権限にかかわらず書き出しに失敗する。
        var parent = directory.Write("logs", "書き出し先を塞ぐファイル");
        var path = Path.Combine(parent, "meltype.log");
        using var file = new LogFile(path);
        const string failedMessage = "ファイルに書き出せなかったログ";
        Log.Info(failedMessage);
        file.Flush();

        Assert.True(!File.Exists(path), "塞がれている間はログファイルを作れない");
        Assert.True(Log.Snapshot().Any(entry => entry.Message == failedMessage), "ファイルに書けなくてもメモリに残す");

        File.Delete(parent);
        Log.Info("書き出し先が復旧した後のログ");
        file.Flush();
        Assert.True(File.ReadAllText(path).Contains("書き出し先が復旧した後のログ", StringComparison.Ordinal), "同じ出力先への次の書き出しが成功する");
    }
}
