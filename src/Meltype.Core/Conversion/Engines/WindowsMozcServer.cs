// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Meltype.Conversion.Engines;

/// <summary>
/// Windows の mozc_server の起動。mozc_server は、最初のスレッドに impersonation token が付いていないと起動を断る
/// (Mozc の sandbox から起動されたかを見ている: base/run_level.cc の GetRunLevel)。Mozc の sandbox は制限した token を付けるが、
/// Meltype は自分の token を複製して付ける (mozc_server が見るのは token があることと、サービスのアカウントでないことだけ)。
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsMozcServer
{
    private const uint CREATE_SUSPENDED = 0x00000004;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
    private const uint CREATE_NO_WINDOW = 0x08000000;
    private const uint TOKEN_DUPLICATE = 0x0002;
    private const uint TOKEN_IMPERSONATE = 0x0004;
    private const uint TOKEN_QUERY = 0x0008;
    private const int SecurityImpersonation = 2;
    private const int TokenImpersonation = 2;
    private const uint SEM_FAILCRITICALERRORS = 0x0001;
    private const uint SEM_NOOPENFILEERRORBOX = 0x8000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public IntPtr lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessW(string? applicationName, char[] commandLine, IntPtr processAttributes, IntPtr threadAttributes,
        bool inheritHandles, uint creationFlags, string environment, string currentDirectory, ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInformation);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint desiredAccess, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(IntPtr token, uint desiredAccess, IntPtr tokenAttributes, int impersonationLevel, int tokenType, out IntPtr newToken);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetThreadToken(ref IntPtr thread, IntPtr token);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);

    [DllImport("kernel32.dll")]
    private static extern uint GetErrorMode();

    /// <summary>mozc_server を起動する。起動できなければ Win32Exception。</summary>
    public static Process Start(string serverPath, string profileDirectory)
    {
        var startup = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
        // 子プロセスを起動するあいだ、DLL が見つからないときのエラーの画面を出さない (子プロセスはこの設定を引き継ぐ)。
        // 子プロセスが引き継ぐのはプロセス全体の設定だけなので、SetThreadErrorMode では効かない。起動したらすぐ戻す。
        // 今の設定に足す (GetErrorMode で読む。SetErrorMode(0) で読むと、一瞬プロセス全体の設定が 0 になる)
        var previousMode = GetErrorMode();
        _ = SetErrorMode(previousMode | SEM_FAILCRITICALERRORS | SEM_NOOPENFILEERRORBOX);
        PROCESS_INFORMATION started;
        try
        {
            // コマンドラインは CreateProcessW が書き換えるので、書ける NUL 終端の配列で渡す
            if (!CreateProcessW(serverPath, $"\"{serverPath}\"\0".ToCharArray(), IntPtr.Zero, IntPtr.Zero, false,
                    CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW, Environment(profileDirectory),
                    Path.GetDirectoryName(serverPath) ?? "", ref startup, out started))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        finally
        {
            _ = SetErrorMode(previousMode);
        }
        var token = IntPtr.Zero;
        var impersonation = IntPtr.Zero;
        Process? process = null;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_DUPLICATE | TOKEN_QUERY, out token)
                || !DuplicateTokenEx(token, TOKEN_IMPERSONATE | TOKEN_QUERY, IntPtr.Zero, SecurityImpersonation, TokenImpersonation, out impersonation)
                || !SetThreadToken(ref started.hThread, impersonation))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            // 動き出す前に、Meltype と一緒に終わるジョブに入れる (Meltype が強制終了されても残らない)
            WindowsProcessJob.Bind(started.hProcess);
            // GetProcessById だけでは Process がハンドルを保持せず、終了後に ExitCode を読めない。
            // DLL の読み込みで即終了しても終了コードを取れるよう、スレッドを再開する前に開く。
            process = Process.GetProcessById(started.dwProcessId);
            _ = process.SafeHandle;
            if (ResumeThread(started.hThread) == uint.MaxValue)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            return process;
        }
        catch
        {
            TerminateProcess(started.hProcess, 1);
            process?.Dispose();
            throw;
        }
        finally
        {
            if (impersonation != IntPtr.Zero) CloseHandle(impersonation);
            if (token != IntPtr.Zero) CloseHandle(token);
            CloseHandle(started.hThread);
            CloseHandle(started.hProcess);
        }
    }

    // このプロセスの環境変数に、mozc_server のプロファイルの場所を足したもの (CreateProcessW の形: 「名前=値」を NUL で区切り、最後に NUL を 2 つ)
    private static string Environment(string profileDirectory)
    {
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry variable in System.Environment.GetEnvironmentVariables())
        {
            variables[(string)variable.Key] = (string?)variable.Value ?? "";
        }
        variables[MozcServer.ProfileVariable] = profileDirectory;
        var block = new StringBuilder();
        foreach (var (name, value) in variables) block.Append(name).Append('=').Append(value).Append('\0');
        return block.Append('\0').ToString();
    }
}
