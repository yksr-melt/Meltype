// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Meltype.Setup;

/// <summary>Meltype IME の登録。登録・解除そのものは setup-ime.ps1 が行う (PC 全体への登録だけ meltype-ime.ps1 が UAC で昇格する)。</summary>
[SupportedOSPlatform("windows")]
public static class MeltypeIme
{
    private const string Clsid = "{417D801B-A9BD-4C26-BD16-356A825A6998}";

    /// <summary>
    /// このユーザーが Meltype IME を使っているか: PC 全体に登録されていて、このユーザーの言語の一覧にある (TipServer.IsInUserLanguageList と同じ)。
    /// 登録は PC で 1 つなので、ほかのユーザーが登録しただけなら使っていない。
    /// </summary>
    public static bool IsInUse()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var tip = machine.OpenSubKey($@"SOFTWARE\Microsoft\CTF\TIP\{Clsid}");
        if (tip is null) return false;
        using var profiles = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile");
        if (profiles is null) return false;
        foreach (var language in profiles.GetSubKeyNames())
        {
            using var key = profiles.OpenSubKey(language);
            if (key?.GetValueNames().Any(name => name.Contains(Clsid, StringComparison.OrdinalIgnoreCase)) == true) return true;
        }
        return false;
    }

    /// <summary>
    /// app (展開したフォルダー) の Meltype IME を登録する (登録済みで同じ DLL なら何もしない)。登録できたら true。
    /// explain: ウィザードを出さないとき (自動更新・winget) は、UAC の前に Meltype からの確認だと分かる説明を出す (#970)。
    /// </summary>
    public static bool Register(string app, bool explain, SetupLog log) =>
        Run(app, ["-Source", Path.Combine(app, "tip")], explain, log);

    /// <summary>登録を外す (インストール先を消す前に)。</summary>
    public static bool Unregister(string app, bool explain, SetupLog log) => Run(app, ["-Uninstall"], explain, log);

    // 言語の一覧は今のユーザーの設定なので、今のユーザーの権限で動かす
    private static bool Run(string app, string[] args, bool explain, SetupLog log)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in (string[])["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(app, "setup-ime.ps1"), .. args]) start.ArgumentList.Add(arg);
        if (explain) start.ArgumentList.Add("-Explain");
        using var process = Process.Start(start)!;
        process.WaitForExit();
        log.Write($"setup-ime.ps1 {string.Join(' ', args)}: 終了コード {process.ExitCode} (記録: {Path.Combine(Path.GetTempPath(), "Meltype-setup-ime.log")})");
        return process.ExitCode == 0;
    }
}
