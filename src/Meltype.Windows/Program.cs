// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Diagnostics;
using Meltype.UI;

namespace Meltype;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // VSCodeVim などから、エディターにフォーカスを置いたまま IME の開閉を読み書きする。
        if (args.FirstOrDefault() == "--ime")
        {
            if (args is not ([_] or [_, "on" or "off"])) return 2;
            if (WindowsIme.ImeTarget.FromForeground() is not { } target) return 1;
            var imeState = WindowsIme.Imm32ImeController.GetState(target);
            if (imeState.Language != WindowsIme.InputLanguage.Japanese || imeState.Mode == WindowsIme.ImeMode.Unknown) return 1;
            if (args.Length == 2)
            {
                // 起動中に別の欄へ移った場合は、確認した欄の設定を変えない。
                if (target != WindowsIme.ImeTarget.FromForeground()) return 1;
                return WindowsIme.Imm32ImeController.TrySetOpen(target, args[1] == "on", null, timeoutMs: 100) ? 0 : 1;
            }
            using var output = new StreamWriter(Console.OpenStandardOutput());
            output.WriteLine(imeState.Mode == WindowsIme.ImeMode.Open ? "on" : "off");
            return 0;
        }
        // Meltype.exe --version: 版だけを出して終わる (フック・UI は起動しない)。
        // WinExe はコンソールを持たないので、親ターミナル (cmd / PowerShell) に付け直してから書く。
        if (args.FirstOrDefault() == "--version")
        {
            Native.AttachConsole(0xFFFFFFFF);
            using var writer = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            writer.WriteLine($"Meltype {AppInfo.Version}");
            return 0;
        }
        // Meltype.exe --selftest [結果ファイル]: キーボードフックを掛けずに、主な機能が動くかだけを確かめる。
        if (args.FirstOrDefault() == "--selftest") return SelfTest.Run(args.ElementAtOrDefault(1));
        // Meltype.exe --exit: このフォルダーの Meltype を終了させる (インストール・アンインストールと設定アプリ用。管理者として動いていても止められる)。
        // 終了コードは AppSignal.ExitResult。
        if (args.FirstOrDefault() == "--exit") return (int)AppSignal.SendExit();
        // Meltype.exe --open <AppWindow の名前>: このフォルダーの Meltype に画面を開いてもらう (設定アプリ用)。終了コードは AppSignal.OpenResult。
        if (args.FirstOrDefault() == "--open")
            return (int)(AppSignal.ParseWindow(args.ElementAtOrDefault(1)) is { } window ? AppSignal.SendOpen(window) : AppSignal.OpenResult.UnknownWindow);

        // フックを二重に掛けると同じ打鍵を二重に保留・再入力してしまうので、多重起動させない。
        using var mutex = new Mutex(initiallyOwned: true, @"Local\Meltype.SingleInstance", out var createdNew);
        if (!createdNew) return 0;

        // 学習データは確定のたびに書かず、少し後にまとめて書く。終了・ログオフのときに残りを書く
        // (更新の確認 (Updater) は学習データを別に読み込んで書くので、これを渡さずにすぐ書く)
        var saves = new Config.LearningSaves(TimeSpan.FromSeconds(2));
        MeltypeEngine? engine = null;
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error($"UI で例外: {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error($"未処理の例外: {e.ExceptionObject}");
            engine?.Runtime.FlushLog();
            WriteCrashLog(e.ExceptionObject);
            saves.FlushAll();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => saves.FlushAll();

        if (!AppPaths.IsPortable) AppPaths.MigrateFromOldName();
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"データ保存先を作成できませんでした。保存先に書き込めることを確認してください。\n\n{AppPaths.DataDirectory}\n\n{ex.Message}",
                "Meltype", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        var state = AppState.Load(AppPaths.StateFile, AppPaths.ConfigFile);
        var settings = Settings.Load(AppPaths.ConfigFile);
        if (!File.Exists(AppPaths.ConfigFile))
        {
            try { settings.Save(AppPaths.ConfigFile); } catch { }
        }

        // ダウンロード済みの新しい版があれば、起動せずに更新する (インストーラーが新しい版を起動する)。
        if (!AppPaths.IsPortable && Updater.ApplyStagedAtStartup(() => settings.AutoUpdate, settings.UpdatePrerelease)) return 0;

        Microsoft.Win32.SystemEvents.SessionEnding += (_, _) => saves.FlushAll();

        try
        {
            engine = new MeltypeEngine(Ime.MeltypeRuntime.OpenDefault(saves));
            engine.Start();
        }
        catch (Exception ex)
        {
            WriteCrashLog(ex);
            MessageBox.Show($"Meltype を開始できませんでした。\n\n{ex.Message}\n\n詳しい内容: {AppPaths.CrashLogFile}", "Meltype", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        // スタートアップのフォルダー・Run の登録 (サインインの後、遅れて起動する) を、すぐ起動するタスクに移す (#283)
        if (!AppPaths.IsPortable) ThreadPool.QueueUserWorkItem(_ => WindowsStartup.MigrateToTask());

        using (engine)
        {
            using var signal = new AppSignal(saves);
            var tray = new TrayApplicationContext(engine, state, saves);
            signal.OpenRequested += tray.Open;
            Application.Run(tray);
        }
        saves.FlushAll();
        return 0;
    }

    private static void WriteCrashLog(object exception) => CrashLog.Write($"Meltype {AppInfo.Version}", exception);
}
