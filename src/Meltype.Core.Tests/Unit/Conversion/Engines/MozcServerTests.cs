// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using Google.Protobuf;
using Meltype.Conversion.Engines;
using Meltype.DevTools;
using Mozc.Ipc;

namespace Meltype.Tests;

public static class MozcServerTests
{
    [Fact]
    public static void Start_ReturnsFalseWhenWindowsServerExitsBeforeConnecting()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var directory = new TempDirectory();
        // 引数なしですぐ終了するプログラムで、IPC を開く前に終了する mozc_server を再現する。
        using var mozc = new MozcServer(Path.Combine(Environment.SystemDirectory, "hostname.exe"), directory.Path);
        Assert.False(mozc.Start());
        Assert.True(mozc.IsInstalled);
    }

    [Theory]
    [InlineData(2u)] // IPC の版が違う
    [InlineData(3u)] // 同梱のものと違う実行ファイル
    public static void Start_DoesNotKillProcessNamedInKeyFile(uint protocolVersion)
    {
        // キーのファイルの PID は、PID の再利用で無関係なプロセスを指すことがある
        if (OperatingSystem.IsWindows()) return;
        using var directory = new TempDirectory();
        var server = directory.Write("mozc_server", "#!/bin/sh\nexit 0\n");
        File.SetUnixFileMode(server, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var profile = directory.File("profile");
        Directory.CreateDirectory(profile);
        // 標準入力を開いたままにすると、sh は終了しない
        using var unrelated = Process.Start(new ProcessStartInfo("/bin/sh") { RedirectStandardInput = true })!;
        try
        {
            var info = new IPCPathInfo { Key = Guid.NewGuid().ToString("N"), ProtocolVersion = protocolVersion, ProcessId = (uint)unrelated.Id };
            File.WriteAllBytes(Path.Combine(profile, ".session.ipc"), info.ToByteArray());
            using var mozc = new MozcServer(server, profile);
            Assert.False(mozc.Start());
            Assert.False(unrelated.HasExited);
        }
        finally
        {
            unrelated.Kill();
            unrelated.WaitForExit();
        }
    }
}
