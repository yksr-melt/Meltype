// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using Meltype.Setup;

namespace Meltype.Tests;

/// <summary>
/// インストーラー (Meltype.Setup.Core) の、インストール先を触らない部分: setup.exe の中身・引数・手順の報告。
/// インストール先を入れ替える流れは packaging/Test-InstallLifecycle.ps1 (CI の windows の lifecycle) が通す。
/// </summary>
public static class SetupTests
{
    // 本物の setup.exe と同じく、エンジン (PE) の後ろに中身を付ける。エンジンにはテストの exe を使う
    private static string Engine => Environment.ProcessPath!;

    private static string NewSetup(TempDirectory root, bool ime = true)
    {
        var app = Path.Combine(root.Path, "app");
        Directory.CreateDirectory(app);
        File.Copy(Engine, Path.Combine(app, "Meltype.exe"));
        foreach (var name in Payload.WizardFiles) root.Write($"app/{name}", name);
        root.Write("app/dotnet/shared/日本語の名前 と 空白.txt", new string('x', 1000));
        root.Write("app/tip/x64/MeltypeTipImpl.dll", new string('t', 300));
        if (ime) root.Write("app/setup-ime.ps1", "# setup-ime");
        var setup = root.File("setup.exe");
        Payload.Pack(Engine, setup, [app, root.Write("THIRD-PARTY-NOTICES.txt", "notices")]);
        return setup;
    }

    [Fact]
    public static void Pack_ThenOpen_ShowsWhatIsInsideByFolder()
    {
        using var root = new TempDirectory();
        var setup = NewSetup(root);

        using var payload = Payload.Open(setup);
        Assert.NotNull(payload);
        var info = payload.Info;
        Assert.Equal(FileVersionInfo.GetVersionInfo(Engine).ProductVersion, info.Version);
        Assert.True(info.HasIme);
        // 「入るもの」の欄に出す大きさ: 直下のファイル (uninstall.exe を含む) と、フォルダーごと
        var engine = new FileInfo(Engine).Length;
        var top = engine * 2 + Payload.WizardFiles.Sum(name => (long)name.Length) + "# setup-ime".Length + "notices".Length;
        Assert.Equal([(Payload.RootPart, top), ("dotnet", 1000L), ("tip", 300L)], info.Parts.OrderBy(part => part.Name == Payload.RootPart ? "" : part.Name));
        Assert.Equal(info.Parts.Sum(part => part.Size), info.Size);
    }

    [Fact]
    public static void ExtractAll_WritesEveryFileAndReportsProgressUpToTheTotal()
    {
        using var root = new TempDirectory();
        var setup = NewSetup(root);
        var target = root.File("target");

        using var payload = Payload.Open(setup)!;
        var reported = new List<(string Name, long Done)>();
        payload.ExtractAll(target, (name, done) => reported.Add((name, done)));

        Assert.Equal(new string('x', 1000), File.ReadAllText(Path.Combine(target, "dotnet", "shared", "日本語の名前 と 空白.txt")));
        Assert.Equal(File.ReadAllBytes(Engine), File.ReadAllBytes(Path.Combine(target, Payload.Uninstaller)));
        Assert.True(File.Exists(Path.Combine(target, "THIRD-PARTY-NOTICES.txt")));
        Assert.Equal(payload.Info.Size, reported[^1].Done);
        // ウィザードの画面は、中身の先頭にある設定アプリだけを展開して出す
        Assert.Equal(Payload.WizardFiles, reported.Take(Payload.WizardFiles.Length).Select(file => file.Name));
    }

    [Fact]
    public static void Pack_WithoutTheImeSetupScript_HasNoIme()
    {
        using var root = new TempDirectory();
        using var payload = Payload.Open(NewSetup(root, ime: false))!;
        Assert.False(payload.Info.HasIme);
    }

    [Fact]
    public static void Open_ReturnsNullForAnExeWithoutContents()
    {
        // インストール先の uninstall.exe と、途中までしかダウンロードできなかった setup.exe
        using var root = new TempDirectory();
        var setup = NewSetup(root);
        var broken = root.File("broken.exe");
        var bytes = File.ReadAllBytes(setup);
        File.WriteAllBytes(broken, bytes[..^1000]);

        Assert.Null(Payload.Open(Engine));
        Assert.Null(Payload.Open(broken));
    }

    [Fact]
    public static void Pack_WithASignedEngine_FindsTheContents()
    {
        // 署名したエンジンの PE ヘッダーは、エンジンの末尾の証明書のテーブルを指す (Build-Package.ps1 は Sign の後に Pack する)
        using var root = new TempDirectory();
        var bytes = File.ReadAllBytes(Engine);
        var offset = (bytes.Length + 7) / 8 * 8;
        var signed = new byte[offset + 64];
        bytes.CopyTo(signed, 0);
        var pe = BitConverter.ToInt32(signed, 0x3C);
        var security = pe + 24 + (BitConverter.ToUInt16(signed, pe + 24) == 0x20B ? 112 : 96) + 4 * 8;
        BitConverter.TryWriteBytes(signed.AsSpan(security), offset);
        BitConverter.TryWriteBytes(signed.AsSpan(security + 4), 64);
        var engine = root.File("engine.exe");
        File.WriteAllBytes(engine, signed);
        var app = Path.Combine(root.Path, "app");
        Directory.CreateDirectory(app);
        File.Copy(Engine, Path.Combine(app, "Meltype.exe"));
        foreach (var name in Payload.WizardFiles) root.Write($"app/{name}", name);
        var setup = root.File("setup.exe");

        Payload.Pack(engine, setup, [app]);

        using var payload = Payload.Open(setup);
        Assert.NotNull(payload);
    }

    [Fact]
    public static void Pack_WithoutMeltypeExe_Fails()
    {
        using var root = new TempDirectory();
        foreach (var name in Payload.WizardFiles) root.Write($"app/{name}", name);
        Assert.Throws<FileNotFoundException>(() => Payload.Pack(Engine, root.File("setup.exe"), [Path.Combine(root.Path, "app")]));
    }

    [Theory]
    // 自動更新 (WindowsUpdate.Apply) が渡すもの
    [InlineData("/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /LOG=\"C:\\t\\setup.log\"", SetupMode.Silent, false, "C:\\t\\setup.log", null, null)]
    // Install-Meltype.ps1 -NoIme
    [InlineData("/SILENT /MERGETASKS=\"!meltypeime\"", SetupMode.Progress, false, null, false, null)]
    [InlineData("/VERYSILENT /SILENT /MERGETASKS=meltypeime,!startup", SetupMode.Silent, false, null, true, false)]
    // 「設定 → アプリ」の QuietUninstallString
    [InlineData("/UNINSTALL /VERYSILENT", SetupMode.Silent, true, null, null, null)]
    [InlineData("", SetupMode.Wizard, false, null, null, null)]
    public static void Parse_AcceptsInnoSetupArguments(string args, SetupMode mode, bool uninstall, string? log, bool? ime, bool? startup)
    {
        var options = SetupOptions.Parse(args.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(new SetupOptions(mode, uninstall, log, ime, startup), options);
    }

    [Theory]
    [InlineData("/DIR=C:\\Meltype")]
    [InlineData("/MERGETASKS=desktopicon")]
    public static void Parse_RejectsUnknownArguments(string arg) => Assert.Throws<ArgumentException>(() => SetupOptions.Parse([arg]));

    [Fact]
    public static void Report_MarksTheRunningStepAsFailed()
    {
        using var root = new TempDirectory();
        var log = new SetupLog(root.File("setup.log"));
        var states = new StepState[3];
        var report = new SetupReport(log, ["展開", "登録", "入れ替え"], (index, state) => states[index] = state);

        report.Run(0, () => { });
        report.Skip(1);
        Assert.Throws<IOException>(() => report.Run(2, () => throw new IOException("使用中")));
        report.FailRunning();

        Assert.Equal([StepState.Done, StepState.Skipped, StepState.Failed], states);
        Assert.Contains("[Failed] 入れ替え", File.ReadAllText(log.Path), StringComparison.Ordinal);
    }
}
