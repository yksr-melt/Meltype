// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Ime;

namespace Meltype.Tests;

public static class CodeProfileTests
{
    [Fact]
    public static void LineContext_MultiLineStringsAndComments()
    {
        var settings = new Settings();
        // Python の """ の中の行 (本文) で日本語が打てなかった
        Assert.Equal(LineKind.String, LineContext.ClassifyText("def f():\n    \"\"\"\n    ", settings));
        Assert.Equal(LineKind.String, LineContext.ClassifyText("x = '''\nほん", settings));
        Assert.Equal(LineKind.Comment, LineContext.ClassifyText("/*\n  説明", settings));
        Assert.Equal(LineKind.Comment, LineContext.ClassifyText("<!--\n", settings));
        // 閉じた後はコード
        Assert.Equal(LineKind.Code, LineContext.ClassifyText("\"\"\"\ndoc\n\"\"\"\nx = ", settings));
        Assert.Equal(LineKind.Code, LineContext.ClassifyText("/* a */\nint x = ", settings));
        // コメント・1 行の文字列の中の """ /* は数えない
        Assert.Equal(LineKind.Code, LineContext.ClassifyText("# \"\"\" in comment\nx = ", settings));
        Assert.Equal(LineKind.Code, LineContext.ClassifyText("s = \"/*\"\nx = ", settings));
    }

    [Fact]
    public static void LineContext_HashBoundariesAcrossLines()
    {
        var settings = new Settings();
        foreach (var terminal in new[] { false, true })
            foreach (var newline in new[] { "\n", "\r\n" })
            {
                // 指令の見出し・診断文にある記号は、次の行のコメント・文字列を開かない。
                foreach (var before in new[] { "#region /*", "#error \"\"\"", "#warning '''", "/* 説明 */ #region /*" })
                    Assert.Equal(LineKind.Code, LineContext.ClassifyText(before + newline + "int x = ", settings, terminal), before);
                Assert.Equal(LineKind.Comment, LineContext.ClassifyText("#define NAME /* 説明" + newline, settings, terminal));
                Assert.Equal(LineKind.Comment, LineContext.ClassifyText("#foo<!--" + newline, settings, terminal));
                Assert.Equal(LineKind.Comment, LineContext.ClassifyText("echo `cmd #region ` /* 説明" + newline + "next", settings, terminal));
                Assert.Equal(LineKind.Code, LineContext.ClassifyText("/* 前の行" + newline + " */ #region 見出し", settings, terminal));
                // 前の行のコメントを閉じた後の #region は行頭の指令ではないので、後ろの /* がコメントを開く。
                Assert.Equal(LineKind.Comment, LineContext.ClassifyText("/* 前の行" + newline + " */ #region /* 説明" + newline, settings, terminal));
                Assert.Equal(LineKind.Code, LineContext.ClassifyText("/* outer" + newline + "/* text */ #region ", settings, terminal));
                Assert.Equal(LineKind.Comment, LineContext.ClassifyText("/* outer" + newline + "/* text */ #region /* open" + newline + "next", settings, terminal));
                // 今の行の /* はコメントでも、実行済みのコマンドから次のプロンプトへは持ち越さない。
                if (terminal)
                {
                    Assert.Equal(LineKind.Comment, LineContext.ClassifyText("echo $# /* 説明", settings, terminal));
                    Assert.Equal(LineKind.Code, LineContext.ClassifyText("echo $# /* 説明" + newline + "$ ", settings, terminal));
                }
            }
    }

    [Fact]
    public static void Settings_CodeAppsAreCode()
    {
        var settings = new Settings();
        Assert.Equal(AppProfile.Code, settings.ProfileFor("Code.exe"));
        Assert.Equal(AppProfile.Code, settings.ProfileFor("windowsterminal.exe"), "大文字小文字は区別しない");
        Assert.Equal(AppProfile.General, settings.ProfileFor("chrome.exe"));
        Assert.Equal(AppProfile.Code, settings.Clone().ProfileFor("Code.exe"), "複製しても種類を保つ");

        // v3 の設定ファイル (種類が無い) を読み込むと、コードエディター・ターミナルが「コード」になる。ユーザーが OFF にしたものは OFF のまま。
        var old = new Settings { SettingsVersion = 3, AppRules = [new AppRule { Process = "Code.exe", Enabled = false }, new AppRule { Process = "chrome.exe" }] };
        old.Migrate();
        Assert.Equal(AppProfile.Code, old.ProfileFor("Code.exe"));
        Assert.True(!old.IsAppEnabled("Code.exe"), "OFF のまま");
        Assert.Equal(AppProfile.Code, old.ProfileFor("pwsh.exe"), "足りないコードアプリを追加");
        Assert.Equal(AppProfile.General, old.ProfileFor("chrome.exe"));
    }

    [Fact]
    public static void AppRules_LaterRuleForTheSameApp_Wins()
    {
        // #233: 既定の一覧の Code.exe (コード) の後ろに、config.json で Enabled: false の Code.exe を足しても OFF にならなかった
        using var directory = new TempDirectory();
        var config = directory.File("config.json");
        var settings = new Settings();
        settings.AppRules.Add(new AppRule { Process = "code.exe", Enabled = false });
        settings.Save(config);
        var loaded = Settings.Load(config);
        Assert.True(!loaded.IsAppEnabled("Code.exe"), "後から足した OFF を使う");
        Assert.Equal(1, loaded.AppRules.Count(r => string.Equals(r.Process, "Code.exe", StringComparison.OrdinalIgnoreCase)), "1 つにまとめる");
        Assert.True(loaded.IsAppEnabled("pwsh.exe"), "ほかのアプリはそのまま");
    }

    [Fact]
    public static void Settings_CustomAppKinds()
    {
        // 報告: アプリ別設定の種類を、一般とコードだけでなく自分で作れるように。
        var settings = new Settings
        {
            AutoDetection = true,
            AppKinds = [new AppKind { Name = "チャット", Base = AppProfile.General, AutoDetection = false, LiveConversion = false }],
            AppRules = [new AppRule { Process = "Discord.exe", Kind = "チャット" }, new AppRule { Process = "Code.exe", Profile = AppProfile.Code }],
        };
        Assert.True(!settings.ForApp("discord.exe").AutoDetection, "独自の種類の自動判定");
        Assert.True(!settings.ForApp("Discord.exe").LiveConversion, "独自の種類のライブ変換");
        Assert.True(settings.ForApp("chrome.exe").AutoDetection, "ほかのアプリは全体の設定");
        Assert.Equal(AppProfile.Code, settings.ProfileFor("Code.exe"));

        using var directory = new TempDirectory();
        var path = directory.File("config.json");
        settings.Save(path);
        var loaded = Settings.Load(path);
        Assert.Equal("チャット", loaded.KindFor("Discord.exe")?.Name, "保存して読み込んでも種類を保つ");
        Assert.True(!loaded.Clone().ForApp("Discord.exe").AutoDetection, "複製しても保つ");
        // 消した項目 (独自の種類の「最初は英数」) が残っている config.json も読める
        File.WriteAllText(path, $"{{\"SettingsVersion\":{Settings.CurrentVersion},\"AppKinds\":[{{\"Name\":\"チャット\",\"StartInEnglish\":true}}]}}");
        Assert.Equal("チャット", Settings.Load(path).AppKinds.Single().Name, "消した項目は無視する");
    }
}
