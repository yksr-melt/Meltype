// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Meltype.Setup;

/// <summary>
/// Meltype を取り除く。インストール先の uninstall.exe は、自分を一時フォルダーに移してから呼ぶ (動いている exe は消せないが、名前は変えられる。MeltypeSetup の Program)。
/// データのフォルダー (<see cref="Installer.DataDirectory"/>) は、選んだときだけ消す (入れ直したときにも使えるよう、既定は残す)。
/// </summary>
[SupportedOSPlatform("windows")]
public static class Uninstaller
{
    /// <summary>アンインストールの手順。<see cref="SetupReport"/> に渡す番号は、この並びの位置。</summary>
    public static IReadOnlyList<string> Steps { get; } =
        ["動いている Meltype を終了", "Meltype IME の登録を解除", "Windows の起動時の起動をやめる", "スタートメニューから削除", "ファイルを削除", "アプリの一覧から削除", "設定・学習データを削除"];

    private const int StopStep = 0, ImeStep = 1, StartupStep = 2, ShortcutStep = 3, FilesStep = 4, RegisterStep = 5, DataStep = 6;

    /// <summary>
    /// silent: 画面を出していない (Meltype IME の登録を外す UAC の前に説明を出す)。deleteData: データのフォルダーも消す。
    /// 消せなければ IOException など (途中まで消したまま)。
    /// </summary>
    public static void Uninstall(bool silent, bool deleteData, SetupLog log, SetupReport report)
    {
        var app = Installer.AppDirectory;
        log.Write($"アンインストール: {app} (データも消す: {deleteData})");
        try
        {
            report.Run(StopStep, () => MeltypeProcesses.Stop(app, log));
            // インストール先を消す前に外す (setup-ime.ps1 はインストール先にある)。画面の無いアンインストール (winget uninstall) でも外す
            if (File.Exists(Path.Combine(app, "setup-ime.ps1"))) report.Run(ImeStep, () => MeltypeIme.Unregister(app, explain: silent, log));
            else report.Skip(ImeStep);
            // Windows の起動時に起動する登録: タスク・スタートアップのフォルダー・Run (Meltype.Core の WindowsStartup が作るもの)
            report.Run(StartupStep, () =>
            {
                Schtasks(log, "/Delete", "/TN", "Meltype", "/F");
                using (var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true)) run?.DeleteValue("Meltype", throwOnMissingValue: false);
                File.Delete(Installer.StartupShortcut);
            });
            report.Run(ShortcutStep, () => File.Delete(Installer.StartMenuShortcut));
            report.Run(FilesStep, () => Installer.Retry(() =>
            {
                if (Directory.Exists(app)) Directory.Delete(app, recursive: true);
            }, log));
            report.Run(RegisterStep, () =>
            {
                Registry.CurrentUser.DeleteSubKeyTree(Installer.UninstallKey, throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree(Installer.InnoUninstallKey, throwOnMissingSubKey: false);
            });
            if (deleteData) report.Run(DataStep, () => Installer.Retry(() =>
            {
                if (Directory.Exists(Installer.DataDirectory)) Directory.Delete(Installer.DataDirectory, recursive: true);
            }, log));
            else report.Skip(DataStep);
            log.Write("アンインストールしました。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"失敗: {ex}");
            report.FailRunning();
            throw;
        }
    }

    private static void Schtasks(SetupLog log, params string[] args)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        _ = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(10_000)) process.Kill();
        // タスクが無ければ 1
        log.Write($"schtasks {string.Join(' ', args)}: 終了コード {(process.HasExited ? process.ExitCode : -1)}");
    }
}
