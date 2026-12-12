// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Meltype.Conversion.Engines;

/// <summary>Windows: 変換エンジン (mozc_server・Zenzai の変換ヘルパー) の子プロセスの起動。</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsChildProcess
{
    private const uint SEM_FAILCRITICALERRORS = 0x0001;
    private const uint SEM_NOOPENFILEERRORBOX = 0x8000;

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);

    [DllImport("kernel32.dll")]
    private static extern uint GetErrorMode();

    /// <summary>
    /// start を呼ぶあいだ、DLL が見つからないときのエラーの画面を出さない (子プロセスはこの設定を引き継ぐ)。
    /// 子プロセスが引き継ぐのはプロセス全体の設定だけなので、SetThreadErrorMode では効かない。起動したらすぐ戻す。
    /// 今の設定に足す (GetErrorMode で読む。SetErrorMode(0) で読むと、一瞬プロセス全体の設定が 0 になる)
    /// </summary>
    public static T WithoutErrorDialog<T>(Func<T> start)
    {
        var previousMode = GetErrorMode();
        _ = SetErrorMode(previousMode | SEM_FAILCRITICALERRORS | SEM_NOOPENFILEERRORBOX);
        try
        {
            return start();
        }
        finally
        {
            _ = SetErrorMode(previousMode);
        }
    }

    /// <summary>
    /// 子プロセスが、起動のときに DLL を読み込めずに終わったか (STATUS_DLL_NOT_FOUND / STATUS_ENTRYPOINT_NOT_FOUND / STATUS_INVALID_IMAGE_FORMAT)。
    /// 起動し直しても同じなので、もう試さない。
    /// </summary>
    public static bool IsLoaderFailure(int exitCode) => exitCode is unchecked((int)0xC0000135) or unchecked((int)0xC0000139) or unchecked((int)0xC000007B);
}
