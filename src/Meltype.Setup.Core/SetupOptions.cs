// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Setup;

/// <summary>setup.exe の画面の出し方。</summary>
public enum SetupMode
{
    /// <summary>ウィザードを出す (ダウンロードした setup.exe を開いたとき)。</summary>
    Wizard,

    /// <summary>進み具合の窓だけを出し、聞かずに入れる (/SILENT: Install-Meltype.ps1・winget の既定)。</summary>
    Progress,

    /// <summary>何も出さない (/VERYSILENT: 自動更新・winget の --silent)。</summary>
    Silent,
}

/// <summary>
/// setup.exe・uninstall.exe の引数。Meltype の自動更新 (WindowsUpdate.Apply・1.6.0 以前の install.ps1) は Inno Setup の引数で
/// 実行するので、同じ書き方を受け付ける (/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=…)。
/// Ime・Startup は /MERGETASKS で選んだもの (null なら既定。<see cref="Installer"/> を参照)。
/// </summary>
public sealed record SetupOptions(SetupMode Mode, bool Uninstall, string? LogPath, bool? Ime, bool? Startup)
{
    public static SetupOptions Parse(IEnumerable<string> args)
    {
        var options = new SetupOptions(SetupMode.Wizard, Uninstall: false, LogPath: null, Ime: null, Startup: null);
        foreach (var arg in args)
        {
            var (name, value) = arg.IndexOf('=') is >= 0 and var at ? (arg[..at], arg[(at + 1)..].Trim('"')) : (arg, null);
            options = name.ToUpperInvariant() switch
            {
                "/VERYSILENT" => options with { Mode = SetupMode.Silent },
                "/SILENT" when options.Mode == SetupMode.Wizard => options with { Mode = SetupMode.Progress },
                "/SILENT" => options,
                // メッセージボックスは画面を出さないときには出さず、再起動は求めないので、何もしない
                "/SUPPRESSMSGBOXES" or "/NORESTART" or "/SP-" when value is null => options,
                "/UNINSTALL" when value is null => options with { Uninstall = true },
                "/LOG" => options with { LogPath = string.IsNullOrEmpty(value) ? null : value },
                "/MERGETASKS" when value is not null => MergeTasks(options, value),
                _ => throw new ArgumentException($"知らない引数です: {arg}"),
            };
        }
        return options;
    }

    // Install-Meltype.ps1 -NoIme の /MERGETASKS="!meltypeime" など。! を付けると選ばない
    private static SetupOptions MergeTasks(SetupOptions options, string tasks)
    {
        foreach (var task in tasks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var selected = !task.StartsWith('!');
            options = task.TrimStart('!').ToLowerInvariant() switch
            {
                "meltypeime" => options with { Ime = selected },
                "startup" => options with { Startup = selected },
                _ => throw new ArgumentException($"知らないタスクです: {task}"),
            };
        }
        return options;
    }

    /// <summary>記録の場所。/LOG で指定しなければ一時フォルダー。</summary>
    public string Log => LogPath ?? Path.Combine(Path.GetTempPath(), Uninstall ? "Meltype-uninstall.log" : "Meltype-setup.log");
}
