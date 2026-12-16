// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;

namespace Meltype.Setup;

/// <summary>インストール先のファイルを入れ替える・消す前に、そこから動いているもの (Meltype・設定アプリ・変換エンジン) を止める。</summary>
[SupportedOSPlatform("windows")]
internal static class MeltypeProcesses
{
    public static void Stop(string app, SetupLog log)
    {
        // 管理者として動いている Meltype はこのプロセスから止められないので、まず終了の合図を送る (学習データを書いてから終わる)
        var meltype = Path.Combine(app, "Meltype.exe");
        if (File.Exists(meltype))
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(meltype, ["--exit"]) { UseShellExecute = false, WorkingDirectory = app })!;
                if (!process.WaitForExit(60_000)) log.Write("Meltype.exe --exit が 60 秒で終わりませんでした。");
            }
            catch (Win32Exception ex)
            {
                log.Write($"Meltype.exe --exit を実行できませんでした: {ex.Message}");
            }
        }
        // 残ったもの (変換エンジンのヘルパー・設定アプリなど)。名前ではなく場所で選ぶ: ほかのフォルダーのポータブル版は止めない。
        // ウィザードの画面は、一時フォルダーに展開した設定アプリなので、ここでは止まらない
        var root = Path.TrimEndingDirectorySeparator(app) + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId || process.MainModule?.FileName is not { } path || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    log.Write($"止めます: {path} ({process.Id})");
                    process.Kill();
                    process.WaitForExit(10_000);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // 終わったところか、ほかのユーザー・管理者のプロセス (場所を読めない)
                }
            }
        }
    }
}
