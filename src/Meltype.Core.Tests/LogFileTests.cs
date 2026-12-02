// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text;
using Meltype.Diagnostics;

namespace Meltype.Tests;

internal static class LogFileTests
{
    [Test]
    public static void Flush_PreservesPairsAndReplacesIsolatedSurrogates()
    {
        WithLogFile(path =>
        {
            Log.Info("正常なサロゲートペア: \U0001F9E0");
            Log.Info("孤立サロゲート: A\uD83EB\uDDE0C");
            Log.Info("同じバッチの後続ログ");
            Log.FlushFile();

            var lines = File.ReadAllLines(path, new UTF8Encoding(false, throwOnInvalidBytes: true));
            Assert.True(lines.Any(line => line.EndsWith("正常なサロゲートペア: \U0001F9E0", StringComparison.Ordinal)), "正常な補助平面文字を保つ");
            Assert.True(lines.Any(line => line.EndsWith("孤立サロゲート: A\uFFFDB\uFFFDC", StringComparison.Ordinal)), "孤立した上位・下位サロゲートを置換する");
            Assert.True(lines.Any(line => line.EndsWith("同じバッチの後続ログ", StringComparison.Ordinal)), "同じバッチの後続ログも残す");
        });
    }

    [Test]
    public static void Flush_IoFailureKeepsMemoryLogAndLaterWritesSucceed()
    {
        WithLogFile(path =>
        {
            // ログの親ディレクトリをファイルで塞ぐと、実行ユーザーの権限にかかわらず書き出しに失敗する。
            var parent = Path.GetDirectoryName(path)!;
            File.WriteAllText(parent, "書き出し先を塞ぐファイル");
            const string failedMessage = "ファイルに書き出せなかったログ";
            Log.Info(failedMessage);
            Log.FlushFile();

            Assert.True(!File.Exists(path), "塞がれている間はログファイルを作れない");
            Assert.True(Log.Snapshot().Any(entry => entry.Message == failedMessage), "ファイルに書けなくてもメモリに残す");

            File.Delete(parent);
            Log.Info("書き出し先が復旧した後のログ");
            Log.FlushFile();
            Assert.True(File.ReadAllText(path).Contains("書き出し先が復旧した後のログ", StringComparison.Ordinal), "同じ出力先への次の書き出しが成功する");
        });
    }

    [Test]
    public static void Flush_InvalidPathDoesNotThrow()
    {
        WithLogFile(path =>
        {
            Log.SetFileOutput(path + '\0');
            Log.Info("不正な出力先へのログ");
            Log.FlushFile();
        });
    }

    private static void WithLogFile(Action<string> test)
    {
        var directory = Directory.CreateTempSubdirectory("meltype-log-");
        try
        {
            var path = Path.Combine(directory.FullName, "logs", "meltype.log");
            Log.SetFileOutput(path);
            test(path);
        }
        finally
        {
            Log.SetFileOutput(null);
            directory.Delete(recursive: true);
        }
    }
}
