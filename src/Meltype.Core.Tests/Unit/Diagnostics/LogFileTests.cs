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
    public static void Flush_LaterWritesSucceedAfterIoFailure()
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

        File.Delete(parent);
        Log.Info("書き出し先が復旧した後のログ");
        file.Flush();
        Assert.True(File.ReadAllText(path).Contains("書き出し先が復旧した後のログ", StringComparison.Ordinal), "同じ出力先への次の書き出しが成功する");
    }

    [Fact]
    public static void ReadTail_KeepsLastLinesAndFiltersToDecisions()
    {
        using var directory = new TempDirectory();
        var time = new DateTime(2026, 1, 2, 3, 4, 5, 6);
        var path = directory.Write("meltype.log", string.Join("\n",
        [
            new LogEntry(time, LogLevel.Info, "起動").ToString(),
            new LogEntry(time, LogLevel.Decision, "konn: 日本語").ToString(),
            new LogEntry(time, LogLevel.Warn, "1 行目\n2 行目 [Info] ではない").ToString(),
            new LogEntry(time, LogLevel.Error, "失敗").ToString(),
        ]) + "\n");

        Assert.Equal(["03:04:05.006 [Error] 失敗"], LogFile.ReadTail(path, 1, decisionsOnly: false));
        Assert.Equal(
            ["03:04:05.006 [Decision] konn: 日本語", "03:04:05.006 [Warn] 1 行目", "03:04:05.006 [Error] 失敗"],
            LogFile.ReadTail(path, 10, decisionsOnly: true));
        Assert.Equal([], LogFile.ReadTail(directory.File("none.log"), 10, decisionsOnly: false));
    }
}
