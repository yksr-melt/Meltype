// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Meltype.Config;

/// <summary>
/// このフォルダーの Meltype.exe・設定アプリのプロセスを探す。インストール版とポータブル版 (別のフォルダーのポータブル版どうしも) は
/// データフォルダーが違うので、ほかのフォルダーのプロセスを操作しない。
/// Meltype.exe は多重起動の防止 (Local\Meltype.SingleInstance) をフォルダーをまたいで共有するので、動いているのはどこか 1 つのフォルダーの Meltype.exe だけ。
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsAppProcesses
{
    /// <summary>
    /// Meltype.exe が終了・画面を開く合図を受け取る窓 (Meltype.Windows の AppSignal) の名前。どのフォルダーの Meltype.exe も同じ名前で作る。
    /// 前の版の Meltype.exe --exit (インストーラーが実行する) と、動いている前の版の Meltype が、互いに窓を見つけられるように名前を変えない。
    /// </summary>
    public const string SignalCaption = "Meltype.ExitSignal";

    /// <summary>
    /// このフォルダーの Meltype.exe の合図の窓。Meltype.exe が起動の途中 (合図の窓をまだ作っていない) なら、作るまで最長 wait 待つ。
    /// このフォルダーの Meltype.exe が動いていなければ IntPtr.Zero。
    /// </summary>
    public static IntPtr FindSignal(TimeSpan wait)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            for (var window = FindWindowEx(IntPtr.Zero, IntPtr.Zero, null, SignalCaption); window != IntPtr.Zero; window = FindWindowEx(IntPtr.Zero, window, null, SignalCaption))
            {
                if (GetWindowThreadProcessId(window, out var id) != 0 && InThisFolder((int)id, "Meltype.exe")) return window;
            }
            if (deadline.Elapsed >= wait || !MeltypeStartingHere()) return IntPtr.Zero;
            Thread.Sleep(100);
        }
    }

    /// <summary>ほかのフォルダーの Meltype.exe の合図の窓があるか (<see cref="FindSignal"/> で見つからなかったとき、何が動いているかを知らせるのに使う)。</summary>
    public static bool SignalExists() => FindWindowEx(IntPtr.Zero, IntPtr.Zero, null, SignalCaption) != IntPtr.Zero;

    public static bool IsAlive(IntPtr window) => IsWindow(window);

    // 自分 (Meltype.exe --exit・--open) 以外の、このフォルダーの Meltype.exe のプロセス。
    // 多重起動の防止で終わるプロセス (ほかのフォルダーの Meltype.exe が動いているとき) は、終わるまで数えられる
    private static bool MeltypeStartingHere()
    {
        var processes = Process.GetProcessesByName("Meltype");
        try
        {
            return processes.Any(p => p.Id != Environment.ProcessId && InThisFolder(p.Id, "Meltype.exe"));
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    /// <summary>
    /// プロセスの実行ファイルが、このフォルダーの fileName か。
    /// Process.MainModule は管理者として動いているプロセスで例外になるので、PROCESS_QUERY_LIMITED_INFORMATION で開ける QueryFullProcessImageName で読む。
    /// </summary>
    public static bool InThisFolder(int processId, string fileName)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
        if (process == IntPtr.Zero) return false;
        try
        {
            var buffer = new char[1024];
            var length = (uint)buffer.Length;
            if (!QueryFullProcessImageName(process, 0, buffer, ref length)) return false;
            return string.Equals(new string(buffer, 0, (int)length), Path.Combine(AppContext.BaseDirectory, fileName), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string windowName);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, char[] name, ref uint size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
