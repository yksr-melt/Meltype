// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.InteropServices;
using Meltype.Config;

namespace Meltype;

/// <summary>
/// 動いている Meltype に、ほかのプロセスから合図を送る: 終了 (Meltype.exe --exit。インストール・アンインストールの前に使う) と、
/// 画面を開く (Meltype.exe --open。設定アプリが使う)。どちらも、このフォルダーの Meltype にだけ送る (<see cref="WindowsAppProcesses"/>)。
/// 管理者として動いている Meltype は、ふつうの権限のプロセスからは止められない (Stop-Process が拒否される) ので、
/// 見えない窓で合図を受け取り、ふつうの権限からの合図も受け付ける (ChangeWindowMessageFilterEx)。
/// </summary>
internal sealed class AppSignal : NativeWindow, IDisposable
{
    // 前の版は画面を開く合図を知らないので、受け取っても何もしない
    private const uint MSGFLT_ALLOW = 1;
    private static readonly uint ExitMessage = RegisterWindowMessage("Meltype.Exit");
    private static readonly uint OpenMessage = RegisterWindowMessage("Meltype.Open");

    /// <summary>画面を開く合図が届いた (UI スレッド)。</summary>
    public event Action<AppWindow>? OpenRequested;

    private readonly LearningSaves _saves;

    public AppSignal(LearningSaves saves)
    {
        _saves = saves;
        CreateHandle(new CreateParams { Caption = WindowsAppProcesses.SignalCaption });
        // ふつうの権限からの合図を受け付けるのは、管理者として動いているときだけ。ふつうの権限で動いているときは、
        // 送り手 (インストーラーなど) からはそのまま届く。広げると、サンドボックス (整合性レベル Low) のプロセスからも終了させられてしまう。
        if (!Input.ForegroundTracker.SelfElevated) return;
        ChangeWindowMessageFilterEx(Handle, ExitMessage, MSGFLT_ALLOW, IntPtr.Zero);
        ChangeWindowMessageFilterEx(Handle, OpenMessage, MSGFLT_ALLOW, IntPtr.Zero);
    }

    protected override void WndProc(ref Message m)
    {
        if (ExitMessage != 0 && m.Msg == (int)ExitMessage)
        {
            Diagnostics.Log.Info("終了の合図を受け取りました (インストール・アンインストール)。");
            // 合図の後すぐに強制終了されることがあるので、まだ書いていない学習データを先に書く
            _saves.FlushAll();
            Application.Exit();
            return;
        }
        // 値はほかのプロセスが決めるので、知らない値は無視する
        if (OpenMessage != 0 && m.Msg == (int)OpenMessage)
        {
            var window = (AppWindow)(int)m.WParam;
            if (Enum.IsDefined(window)) OpenRequested?.Invoke(window);
            return;
        }
        base.WndProc(ref m);
    }

    /// <summary>Meltype.exe --exit の結果 (終了コード)。</summary>
    public enum ExitResult
    {
        Exited = 0,
        NotRunning = 1,
        /// <summary>合図を送れなかったか、送ってから 5 秒たっても窓が残っている。</summary>
        StillRunning = 2,
        /// <summary>このフォルダーの Meltype は動いておらず、ほかのフォルダー (インストール版・ほかのポータブル版) の Meltype が動いている。そちらは止めない。</summary>
        OtherFolderRunning = 3,
    }

    // 起動の途中の Meltype が合図の窓を作るまで待つ時間 (起動の直後に設定アプリから終了・画面を開くとき)
    private static readonly TimeSpan StartupWait = TimeSpan.FromSeconds(10);

    /// <summary>このフォルダーの Meltype に終了の合図を送り、学習データを書いて窓を閉じるまで (最長 5 秒) 待つ。</summary>
    public static ExitResult SendExit()
    {
        var window = WindowsAppProcesses.FindSignal(StartupWait);
        if (window == IntPtr.Zero) return WindowsAppProcesses.SignalExists() ? ExitResult.OtherFolderRunning : ExitResult.NotRunning;
        if (!PostMessage(window, ExitMessage, IntPtr.Zero, IntPtr.Zero)) return ExitResult.StillRunning;
        // インストーラーはこの後すぐに強制終了する
        for (var i = 0; i < 50 && IsWindow(window); i++) Thread.Sleep(100);
        return IsWindow(window) ? ExitResult.StillRunning : ExitResult.Exited;
    }

    /// <summary>--open の引数の画面の名前 (<see cref="AppWindow"/> の名前と完全に一致するものだけ。数字・大文字小文字の違いは受け取らない)。</summary>
    public static AppWindow? ParseWindow(string? name) => Enum.GetNames<AppWindow>().Contains(name) ? Enum.Parse<AppWindow>(name!) : null;

    /// <summary>Meltype.exe --open の結果 (終了コード)。</summary>
    public enum OpenResult
    {
        Opened = 0,
        NotRunning = 1,
        UnknownWindow = 2,
        /// <summary>このフォルダーの Meltype は動いておらず、ほかのフォルダー (インストール版・ほかのポータブル版) の Meltype が動いている。</summary>
        OtherFolderRunning = 3,
    }

    /// <summary>このフォルダーの Meltype に画面を開く合図を送る。</summary>
    public static OpenResult SendOpen(AppWindow open)
    {
        var window = WindowsAppProcesses.FindSignal(StartupWait);
        if (window != IntPtr.Zero) return PostMessage(window, OpenMessage, (int)open, IntPtr.Zero) ? OpenResult.Opened : OpenResult.NotRunning;
        return WindowsAppProcesses.SignalExists() ? OpenResult.OtherFolderRunning : OpenResult.NotRunning;
    }

    public void Dispose() => DestroyHandle();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr changeFilterStruct);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
}
