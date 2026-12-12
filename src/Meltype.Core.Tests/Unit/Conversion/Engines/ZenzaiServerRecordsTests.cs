// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Engines;

namespace Meltype.Tests;

/// <summary>
/// 起動した llama-server の記録 (ZenzaiConverter.ServerRecords) と、強制終了された Meltype が残した llama-server を終わらせる処理。
/// llama-server の代わりに本物の sleep のプロセスを起動する。
/// </summary>
public static class ZenzaiServerRecordsTests
{
    [Fact]
    public static void StaleServerFromAKilledMeltype_IsEnded()
    {
        // Meltype が強制終了されて llama-server が残ったときは、次の Meltype が終わらせる (PID と名前と起動した時刻が合うときだけ)
        if (OperatingSystem.IsWindows()) return;
        using var records = new TempDirectory();
        using var stale = Sleep();
        var (ownerPid, ownerTicks) = EndedProcess();
        var file = ZenzaiConverter.RecordServer(records.Path, stale.Id, "sleep", Ticks(stale), ownerPid, ownerTicks);
        try
        {
            ZenzaiConverter.EndStaleServers(records.Path);
            Assert.True(stale.WaitForExit(5000), "持ち主が終わったサーバーを終わらせる");
            Assert.True(!File.Exists(file), "終わらせたサーバーの記録は消す");
        }
        finally
        {
            if (!stale.HasExited) stale.Kill();
        }
    }

    [Fact]
    public static void ServerOfARunningMeltype_IsNotEnded()
    {
        // 自己診断 (--self-test) などで別の Meltype が Zenzai を起動しても、動いている IME の llama-server は止めない
        if (OperatingSystem.IsWindows()) return;
        using var records = new TempDirectory();
        using var server = Sleep();
        var file = ZenzaiConverter.RecordServer(records.Path, server.Id, "sleep", Ticks(server), Environment.ProcessId, Ticks(System.Diagnostics.Process.GetCurrentProcess()));
        try
        {
            ZenzaiConverter.EndStaleServers(records.Path);
            Assert.True(!server.WaitForExit(2000), "持ち主が動いているサーバーは終わらせない");
            Assert.True(File.Exists(file), "持ち主が動いている間は記録を残す");
        }
        finally
        {
            if (!server.HasExited) server.Kill();
        }
    }

    [Fact]
    public static void ProcessWithReusedPid_IsNotEnded()
    {
        // PID が使い回されて、同じ名前の別のプロセス (ユーザーが自分で動かしている llama-server など) になっていたら終わらせない
        if (OperatingSystem.IsWindows()) return;
        using var records = new TempDirectory();
        using var other = Sleep();
        var (ownerPid, ownerTicks) = EndedProcess();
        ZenzaiConverter.RecordServer(records.Path, other.Id, "sleep", Ticks(other) - 1, ownerPid, ownerTicks);
        try
        {
            ZenzaiConverter.EndStaleServers(records.Path);
            Assert.False(other.WaitForExit(2000), "起動した時刻が違うプロセスは終わらせない");
        }
        finally
        {
            if (!other.HasExited) other.Kill();
        }
    }

    [Fact]
    public static void RecordOfThePreviousVersion_IsComparedInItsUnit()
    {
        // 起動した時刻を StartTime (UTC の tick) で書いていた版の記録 (5 行) も、その単位で持ち主を照合する。持ち主が動いている記録は残す。
        // Linux ではその単位でサーバーが同じプロセスか確かめられないので、持ち主が終わった記録は消すだけで、サーバーは終わらせない
        if (OperatingSystem.IsWindows()) return;
        using var stale = Sleep();
        using var server = Sleep();
        var (ownerPid, ownerTicks) = EndedProcess(UtcTicks);
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        using var records = new TempDirectory();
        var staleFile = records.Write($"{stale.Id}.pid", $"{stale.Id}\nsleep\n{UtcTicks(stale)}\n{ownerPid}\n{ownerTicks}");
        var serverFile = records.Write($"{server.Id}.pid", $"{server.Id}\nsleep\n{UtcTicks(server)}\n{self.Id}\n{UtcTicks(self)}");
        try
        {
            ZenzaiConverter.EndStaleServers(records.Path);
            if (OperatingSystem.IsLinux()) Assert.True(!stale.WaitForExit(2000), "Linux の旧版の記録のサーバーは終わらせない");
            else Assert.True(stale.WaitForExit(5000), "持ち主が終わったサーバーを終わらせる");
            Assert.True(!File.Exists(staleFile), "持ち主が終わった記録は消す");
            Assert.True(!server.WaitForExit(2000), "持ち主が動いているサーバーは終わらせない");
            Assert.True(File.Exists(serverFile), "持ち主が動いている間は記録を残す");
        }
        finally
        {
            if (!stale.HasExited) stale.Kill();
            if (!server.HasExited) server.Kill();
        }
    }

    [Fact]
    public static void RecordsInTheSharedTempFolder_AreNotRead()
    {
        // 記録はユーザーのデータフォルダーに置き、一時フォルダー (Linux ではすべてのユーザーが書ける /tmp) の記録は読まない
        using var data = new TempDirectory();
        var records = ZenzaiConverter.ServerRecords(data.Path);
        Assert.True(records.StartsWith(data.Path, StringComparison.Ordinal), records);
        if (OperatingSystem.IsWindows()) return;
        using var other = Sleep();
        var (ownerPid, ownerTicks) = EndedProcess();
        var shared = Path.Combine(Path.GetTempPath(), "meltype-zenzai");
        Directory.CreateDirectory(shared);
        var file = Path.Combine(shared, $"{other.Id}.pid");
        File.WriteAllText(file, $"{other.Id}\nsleep\n{Ticks(other)}\n{ownerPid}\n{ownerTicks}\n{(OperatingSystem.IsLinux() ? "proc-starttime" : "utc-ticks")}");
        try
        {
            ZenzaiConverter.EndStaleServers(records);
            Assert.False(other.WaitForExit(2000), "一時フォルダーの記録のプロセスは終わらせない");
            Assert.True(File.Exists(file), "一時フォルダーの記録は読まない");
        }
        finally
        {
            if (!other.HasExited) other.Kill();
            File.Delete(file);
        }
    }

    private static long UtcTicks(System.Diagnostics.Process process) => process.StartTime.ToUniversalTime().Ticks;

    private static System.Diagnostics.Process Sleep() =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("sleep", "120") { UseShellExecute = false })!;

    private static long Ticks(System.Diagnostics.Process process) => ZenzaiConverter.StartStamp(process);

    /// <summary>終わったプロセス (強制終了された持ち主の Meltype の代わり) の PID と起動した時刻。</summary>
    private static (int Pid, long Ticks) EndedProcess(Func<System.Diagnostics.Process, long>? stamp = null)
    {
        using var ended = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("sleep", "0.2") { UseShellExecute = false })!;
        var ticks = (stamp ?? Ticks)(ended);
        ended.WaitForExit();
        return (ended.Id, ticks);
    }
}
