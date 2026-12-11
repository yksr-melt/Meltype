// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Meltype.Setup;

/// <summary>インストールできなかった。Message は利用者に見せる文。</summary>
public sealed class InstallException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// ウィザードで選んだもの。Ime: Meltype IME を新しく登録するか (このユーザーが使っていれば、選ばなくても更新する)。
/// Startup: Windows の起動時に起動するか (新規インストールのときだけ使う。更新では設定アプリで選んだものを変えない)。
/// </summary>
public sealed record InstallChoice(bool Ime, bool Startup);

/// <summary>
/// Meltype をこのユーザーだけに入れる (管理者権限は使わない)。新規インストール・自動更新・winget・Install-Meltype.ps1 が同じ処理を通る。
/// 動いている Meltype を止める前に隣のフォルダー (Meltype.new) に展開する。フォルダーを入れ替えてから Meltype IME を登録し、
/// 今使っている IME を更新できなければ、退避したフォルダーから前の版に戻す。
/// </summary>
[SupportedOSPlatform("windows")]
public static class Installer
{
    public static string AppDirectory { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Meltype");

    /// <summary>設定・学習データなど (Meltype.Core の AppPaths のインストール版の場所)。アンインストールでは聞いてから消す。</summary>
    public static string DataDirectory { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meltype");

    public static string MeltypeExe => Path.Combine(AppDirectory, "Meltype.exe");

    // 「設定 → アプリ」の項目。winget は名前 (ProductCode) でインストール済みの Meltype を見つける (make-manifests.mjs)
    internal const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Meltype";
    // 1.8.0 までの Inno Setup のインストーラーが作った項目。新しいインストーラーで入れたら消す
    internal const string InnoUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Meltype_is1";

    internal static string StartMenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Meltype.lnk");
    internal static string StartupShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Meltype.lnk");
    private const string Description = "Meltype: 日本語と英語を自動で打ち分ける";

    /// <summary>入っている Meltype の版 (入っていなければ null)。</summary>
    public static string? InstalledVersion() =>
        File.Exists(MeltypeExe) ? FileVersionInfo.GetVersionInfo(MeltypeExe).ProductVersion ?? "?" : null;

    /// <summary>インストールの手順。<see cref="SetupReport"/> に渡す番号は、この並びの位置 (ウィザードは、この順に一覧にする)。</summary>
    public static IReadOnlyList<string> Steps { get; } =
        ["ファイルを展開", "動いている Meltype を終了", "新しい版に入れ替え", "Meltype IME を登録", "スタートメニューに追加", "Windows の起動時に起動", "アプリの一覧に登録"];

    private const int ExtractStep = 0, StopStep = 1, ReplaceStep = 2, ImeStep = 3, ShortcutStep = 4, StartupStep = 5, RegisterStep = 6;

    /// <summary>
    /// setup (setup.exe) の中身を入れる。silent: 画面を出していない (Meltype IME の UAC の前に説明を出す)。
    /// 入れられなければ <see cref="InstallException"/>。前の版が入っていれば、そのまま使えるように起動し直す。
    /// </summary>
    public static void Install(string setup, InstallChoice choice, bool silent, SetupLog log, SetupReport report)
    {
        var staging = AppDirectory + ".new";
        var old = AppDirectory + ".old";
        try
        {
            // 本体の移動中に終了した場合は、退避した版を戻してから作業を始める。
            if (!Directory.Exists(AppDirectory) && Directory.Exists(old)) Retry(() => Directory.Move(old, AppDirectory), log);
            var previousVersion = InstalledVersion();
            var fresh = previousVersion is null;
            log.Write($"インストール: {setup} → {AppDirectory} (前の版: {previousVersion ?? "なし"}, 選択: {choice})");
            PayloadInfo? info = null;
            report.Run(ExtractStep, () =>
            {
                // 前に失敗したときの残り
                DeleteDirectory(staging, log);
                DeleteDirectory(old, log);
                using var payload = Payload.Open(setup) ?? throw new InstallException("インストーラーが壊れています。ダウンロードし直してください。");
                info = payload.Info;
                log.Write($"Meltype {info.Version} ({info.Size:N0} バイト, Meltype IME: {(info.HasIme ? "あり" : "なし")})");
                payload.ExtractAll(staging, (name, done) => report.Detail(name, (double)done / info.Size));
                report.Detail("");
            });
            report.Run(StopStep, () => MeltypeProcesses.Stop(AppDirectory, log));
            report.Run(ReplaceStep, () => Replace(staging, old, log));
            try
            {
                RegisterIme(info!.HasIme, choice.Ime, silent, log, report);
            }
            catch
            {
                // フォルダーを移せない場合は IME の登録に進まない。登録で止まった場合は本体も前の版に戻す。
                Retry(() => Directory.Move(AppDirectory, staging), log);
                if (Directory.Exists(old)) Retry(() => Directory.Move(old, AppDirectory), log);
                throw;
            }
            // 新しい本体と IME が揃ってから、退避した前の版を消す。
            DeleteDirectory(old, log);
            report.Run(ShortcutStep, CreateStartMenuShortcut);
            // 更新では、設定アプリの「Windows の起動時に起動」で選んだものを変えない。
            // スタートアップのショートカットは、Meltype.exe が起動したときにサインインしたらすぐ起動するタスクに移す (WindowsStartup.MigrateToTask)
            if (fresh && choice.Startup) report.Run(StartupStep, () => ShellLink.Create(StartupShortcut, MeltypeExe, Description));
            else report.Skip(StartupStep);
            report.Run(RegisterStep, () => Register(info.Version));
            log.Write("インストールしました。");
        }
        catch (Exception ex) when (ex is not InstallException)
        {
            log.Write($"失敗: {ex}");
            report.FailRunning();
            Restore(staging, log);
            throw new InstallException(ex.Message, ex);
        }
        catch (InstallException ex)
        {
            log.Write($"失敗: {ex.Message}");
            report.FailRunning();
            Restore(staging, log);
            throw;
        }
    }

    /// <summary>
    /// Meltype IME の登録を断られた・失敗したときに本体を入れるかは、このユーザーが Meltype IME を使っているかで決める。
    ///   使っている: 本体も入れない (本体だけ入れると、Meltype.exe が別ビルドの impl と通信できず Meltype キーボードで動く)
    ///   使っていない: 本体は入れる (Meltype キーボードで動く)。ほかのユーザーが登録した PC で、このユーザーのインストール・更新を止めないため
    /// IME の DLL は PC 全体の Program Files にある。使用中の版と新しい本体を揃えられないときは呼び出し側で本体を戻す。
    /// </summary>
    private static void RegisterIme(bool hasIme, bool selected, bool silent, SetupLog log, SetupReport report)
    {
        var inUse = hasIme && MeltypeIme.IsInUse();
        if (!inUse && !selected || !hasIme)
        {
            report.Skip(ImeStep);
            return;
        }
        report.Set(ImeStep, StepState.Running);
        if (MeltypeIme.Register(AppDirectory, explain: silent, log))
        {
            report.Set(ImeStep, StepState.Done);
            return;
        }
        if (inUse)
        {
            throw new InstallException("Meltype IME を更新できなかったので、Meltype を更新しませんでした。前の版のまま使えます。" +
                $"{Environment.NewLine}記録: {Path.Combine(Path.GetTempPath(), "Meltype-setup-ime.log")}");
        }
        // 登録を断っても、Meltype キーボードで使える。あとから設定アプリで動作モードを Meltype IME にすると登録できる
        report.Set(ImeStep, StepState.Failed);
    }

    /// <summary>
    /// 展開したフォルダーを、インストール先と入れ替える。入れ替えられなければ前の版に戻す。
    /// 止めた直後は、ウイルス対策ソフトがファイルを開いていて名前を変えられないことがあるので、少し待ってやり直す。
    /// </summary>
    private static void Replace(string staging, string old, SetupLog log)
    {
        if (Directory.Exists(AppDirectory)) Retry(() => Directory.Move(AppDirectory, old), log);
        try
        {
            Retry(() => Directory.Move(staging, AppDirectory), log);
        }
        catch
        {
            if (Directory.Exists(old)) Retry(() => Directory.Move(old, AppDirectory), log);
            throw;
        }
    }

    private static void CreateStartMenuShortcut()
    {
        // 設定アプリは開くと Meltype.exe も起動する (動いていれば何もしない)
        ShellLink.Create(StartMenuShortcut, Path.Combine(AppDirectory, "MeltypeSettings.exe"), Description);
        // 前の版のスタートメニューの「Meltype の設定」(今は「Meltype」が設定アプリを開く)
        File.Delete(Path.Combine(Path.GetDirectoryName(StartMenuShortcut)!, "Meltype の設定.lnk"));
    }

    private static void Register(string version)
    {
        // 1.6.0 以前の zip 版 (Install.cmd) も同じ名前の項目を作ったので、残っていた値を消してから書く
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(InnoUninstallKey, throwOnMissingSubKey: false);
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        var uninstaller = $"\"{Path.Combine(AppDirectory, Payload.Uninstaller)}\" /UNINSTALL";
        key.SetValue("DisplayName", "Meltype");
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", "Yukishiro");
        key.SetValue("DisplayIcon", MeltypeExe);
        key.SetValue("InstallLocation", AppDirectory);
        key.SetValue("UninstallString", uninstaller);
        key.SetValue("QuietUninstallString", uninstaller + " /VERYSILENT");
        key.SetValue("URLInfoAbout", "https://github.com/yksr-melt/Meltype");
        key.SetValue("HelpLink", "https://github.com/yksr-melt/Meltype/issues");
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        // 「設定 → アプリ」に出す大きさ (KB)
        var size = new DirectoryInfo(AppDirectory).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
        key.SetValue("EstimatedSize", (int)Math.Min(size / 1024, int.MaxValue), RegistryValueKind.DWord);
    }

    /// <summary>
    /// 失敗したときの後片付け: 展開したフォルダーを消し、前の版が入っていれば起動し直す。
    /// 自動更新では前の版はもう終了しているので、起動しないと Meltype が使えないままになる (Meltype.exe は多重起動しないので、動いていれば何もしない)。
    /// </summary>
    private static void Restore(string staging, SetupLog log)
    {
        DeleteDirectory(staging, log);
        if (File.Exists(MeltypeExe)) StartMeltype(log);
    }

    /// <summary>入れた Meltype を起動する。起動できなくてもインストールは終えているので、失敗にせずログに書く。</summary>
    public static void StartMeltype(SetupLog log)
    {
        try
        {
            Process.Start(new ProcessStartInfo(MeltypeExe) { UseShellExecute = false, WorkingDirectory = AppDirectory })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            log.Write($"Meltype を起動できませんでした: {ex.Message}");
        }
    }

    internal static void DeleteDirectory(string directory, SetupLog log)
    {
        if (!Directory.Exists(directory)) return;
        try
        {
            Retry(() => Directory.Delete(directory, recursive: true), log);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"消せませんでした: {directory}: {ex.Message}");
        }
    }

    /// <summary>止めたプロセスのファイルを OS が閉じ終えるまで・ウイルス対策ソフトが読み終えるまで、5 秒ほどやり直す。</summary>
    internal static void Retry(Action action, SetupLog log)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 10)
            {
                log.Write($"やり直します ({attempt}): {ex.Message}");
                Thread.Sleep(500);
            }
        }
    }
}
