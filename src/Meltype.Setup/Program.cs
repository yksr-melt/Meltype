// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Meltype.Setup;

/// <summary>
/// setup.exe (中身付き) と uninstall.exe (中身なし) のエンジン。
///   setup.exe                    ウィザード: 中身から設定アプリを一時フォルダーに出し、--setup で画面を出してもらう
///   setup.exe /SILENT            進み具合の窓だけ (これも設定アプリが出す)
///   setup.exe /VERYSILENT        画面を出さずにここで入れる (自動更新・winget)
///   uninstall.exe /UNINSTALL     アンインストール (画面は設定アプリが出す。/VERYSILENT なら画面を出さずに外す。データは残す)
///   MeltypeSetup.exe pack &lt;setup.exe&gt; &lt;フォルダーかファイル&gt;...   setup.exe を作る (Build-Package.ps1)
/// 終了コードは 0: 終えた・1: 失敗した・2: 取りやめた。
/// </summary>
internal static partial class Program
{
    private const string Title = "Meltype";

    [STAThread]
    private static int Main(string[] args)
    {
        var self = Environment.ProcessPath!;
        if (args is ["pack", var output, .. var inputs])
        {
            // 画面の exe なので、例外で落ちると Windows のエラーの窓が出て CI が止まる。理由は標準エラーに書く (Build-Package.ps1 が読む)
            try
            {
                Payload.Pack(self, output, inputs);
                return 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
        }

        SetupOptions options;
        try
        {
            options = SetupOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            Show(ex.Message, MessageBoxIconError);
            return 1;
        }
        return options.Uninstall ? Uninstall(self, args, options) : options.Mode == SetupMode.Silent ? InstallSilently(self, options) : InstallWithWindow(self, args, options);
    }

    private static int InstallSilently(string self, SetupOptions options)
    {
        var log = new SetupLog(options.Log);
        try
        {
            var fresh = Installer.InstalledVersion() is null;
            // 選ばなければ、新規インストールでは登録する (ウィザードの既定と同じ)。更新では、使っていなければ登録しない (UAC を断った人に毎回聞かない)
            Installer.Install(self, new InstallChoice(options.Ime ?? fresh, options.Startup ?? true), silent: true, log, new SetupReport(log, Installer.Steps));
            Installer.StartMeltype(log);
            return 0;
        }
        catch (InstallException)
        {
            return 1;
        }
    }

    /// <summary>
    /// ウィザードの画面は設定アプリ (Avalonia) で出す。setup.exe に画面の部品を入れずに済み、見た目も設定アプリとそろう。
    /// 設定アプリと描画の DLL を一時フォルダーに展開して実行し、終わったら消す。
    /// </summary>
    private static int InstallWithWindow(string self, string[] args, SetupOptions options)
    {
        var temp = Directory.CreateTempSubdirectory("Meltype-setup-");
        try
        {
            using (var payload = Payload.Open(self))
            {
                if (payload is null)
                {
                    Show("インストーラーの中身がありません。ダウンロードし直してください。\nアンインストールは、Windows の「設定」→「アプリ」からできます。", MessageBoxIconError);
                    return 1;
                }
                payload.ExtractWizardFiles(temp.FullName);
            }
            return RunWindow(temp.FullName, self, args);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (options.Mode == SetupMode.Wizard) Show($"インストーラーを始められませんでした: {ex.Message}", MessageBoxIconError);
            return 1;
        }
        finally
        {
            DeleteLater(temp.FullName);
        }
    }

    /// <summary>
    /// アンインストール。インストール先を消せるように、まず自分 (インストール先の uninstall.exe) を一時フォルダーに移す (動いている exe も名前は変えられる)。
    /// 画面は、インストール先の設定アプリを同じ一時フォルダーに写して出す。取りやめたら、自分をインストール先に戻す。
    /// </summary>
    private static int Uninstall(string self, string[] args, SetupOptions options)
    {
        var temp = Directory.CreateTempSubdirectory("Meltype-uninstall-");
        var moved = Path.Combine(temp.FullName, Payload.Uninstaller);
        var inApp = self.StartsWith(Path.TrimEndingDirectorySeparator(Installer.AppDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        try
        {
            // 移せない (一時フォルダーが別のドライブ) なら、自分とインストール先のフォルダーが残る
            if (inApp) File.Move(self, moved);
        }
        catch (IOException)
        {
            inApp = false;
        }
        try
        {
            return PutBack(options.Mode == SetupMode.Silent ? UninstallSilently(options) : UninstallWithWindow());
        }
        finally
        {
            DeleteLater(temp.FullName);
        }

        int UninstallWithWindow()
        {
            try
            {
                foreach (var name in Payload.WizardFiles) File.Copy(Path.Combine(Installer.AppDirectory, name), Path.Combine(temp.FullName, name));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 設定アプリが消えているなど、画面を出せなければ、聞いてから画面なしで外す
                if (Show($"Meltype をアンインストールしますか?\n(画面を出せませんでした: {ex.Message})", MessageBoxIconQuestion | MessageBoxYesNo) != IdYes) return 2;
                var code = UninstallSilently(options);
                Show(code == 0 ? "Meltype をアンインストールしました。" : $"アンインストールできませんでした。記録: {options.Log}", code == 0 ? MessageBoxIconInformation : MessageBoxIconError);
                return code;
            }
            return RunWindow(temp.FullName, moved, args);
        }

        // 取りやめた・途中で失敗したら、自分をインストール先に戻す (戻さないと一時フォルダーと一緒に消え、アプリの一覧から外せなくなる)
        int PutBack(int code)
        {
            if (code != 0 && inApp && Directory.Exists(Installer.AppDirectory)) File.Move(moved, self);
            return code;
        }
    }

    private static int UninstallSilently(SetupOptions options)
    {
        var log = new SetupLog(options.Log);
        try
        {
            Uninstaller.Uninstall(silent: true, deleteData: false, log, new SetupReport(log, Uninstaller.Steps));
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 1;
        }
    }

    /// <summary>directory の設定アプリで、インストール・アンインストールの画面 (--setup) を出し、閉じるまで待つ。</summary>
    private static int RunWindow(string directory, string self, string[] args)
    {
        var start = new ProcessStartInfo(Path.Combine(directory, Payload.WizardFiles[0])) { UseShellExecute = false, WorkingDirectory = directory };
        foreach (var arg in (string[])["--setup", self, .. args]) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        return process.ExitCode;
    }

    /// <summary>
    /// 一時フォルダーを、この exe が終わってから消す。中に自分 (移した uninstall.exe) がいることがあり、
    /// 設定アプリが終わった直後は、まだ DLL を閉じていないこともあるので、少し待ってから cmd に消させる。
    /// </summary>
    private static void DeleteLater(string directory)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe")) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };
        // ワークアラウンド: timeout は標準入力が無いと待たずに終わるので、ping で 3 秒待つ
        start.Arguments = $"/d /c ping -n 4 127.0.0.1 >nul & rd /s /q \"{directory}\"";
        Process.Start(start)?.Dispose();
    }

    private const uint MessageBoxYesNo = 0x4;
    private const uint MessageBoxIconError = 0x10;
    private const uint MessageBoxIconQuestion = 0x20;
    private const uint MessageBoxIconInformation = 0x40;
    private const int IdYes = 6;

    private static int Show(string text, uint type) => MessageBoxW(0, text, Title, type);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint owner, string text, string caption, uint type);
}
