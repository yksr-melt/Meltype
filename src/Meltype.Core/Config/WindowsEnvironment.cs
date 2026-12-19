// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Meltype.Config;

/// <summary>
/// 不具合報告の実行環境 (<see cref="ProjectInfo.Environment"/>) のうち、Windows でだけ分かる項目。設定アプリが読むので、
/// Meltype.exe のプロセスの状態 (管理者として実行しているか) は入れない。
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsEnvironment
{
    private const int SM_CMONITORS = 80;

    public static IEnumerable<string> Lines(Settings settings) =>
    [
        $"Windows: {Version()}",
        $"モード: {settings.Mode}",
        // 設定アプリは Meltype.exe と同じフォルダーにある
        $"Mozc: {(File.Exists(Path.Combine(AppContext.BaseDirectory, "mozc", "mozc_server.exe")) ? "あり" : "なし")}",
        $"変換ボックス: {settings.CompositionPlacement} / {settings.CompositionSize} / {settings.CompositionTheme} / {settings.CompositionOpacity}",
        $"キーボード: {KeyboardKind()}",
        $"画面: {GetSystemMetrics(SM_CMONITORS)} 枚、拡大率 {GetDpiForSystem() * 100 / 96}%",
    ];

    /// <summary>エディションと版 (Professional 24H2 (ビルド 26100.4351))。OSDescription にはビルド番号しか無い。</summary>
    private static string Version()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var display = key?.GetValue("DisplayVersion") as string;
            var edition = key?.GetValue("EditionID") as string;
            var ubr = key?.GetValue("UBR") is int u ? $".{u}" : "";
            return $"{edition} {display} (ビルド {System.Environment.OSVersion.Version.Build}{ubr})".Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return "?";
        }
    }

    /// <summary>JIS (日本語 106/109) か US (101/104) か。種類 7 が日本語のキーボード。</summary>
    private static string KeyboardKind()
    {
        var type = GetKeyboardType(0);
        var subtype = GetKeyboardType(1);
        return type == 7 ? $"日本語 (JIS、種類 {subtype})" : $"日本語以外 (US など、種類 {type}/{subtype})";
    }

    [DllImport("user32.dll")]
    private static extern int GetKeyboardType(int typeFlag);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();
}
