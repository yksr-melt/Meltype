// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Ime;
using Meltype.Libraries.CodeText;

namespace Meltype.Tests;

public static class CodeProfileTests
{
    [Fact]
    public static void ManualCodeInput_OverridesAppClassification()
    {
        var settings = new Settings();
        var field = new ImeField { Title = "README.md" };
        var terminal = new ImeField { Traits = [ImeTrait.Terminal] };
        Assert.True(CodeLines.CodeFocusOf(field, settings) == CodeFocus.None, "既定は一般の文書");
        settings.CodeInput = CodeInputMode.Code;
        Assert.True(CodeLines.CodeFocusOf(field, settings) == CodeFocus.Editor, "アプリの情報がない欄でもコード入力");
        Assert.True(CodeLines.CodeFocusOf(terminal, settings) == CodeFocus.Terminal, "ターミナルの扱いを残す");
        settings.CodeInput = CodeInputMode.General;
        Assert.True(CodeLines.CodeFocusOf(terminal, settings) == CodeFocus.None, "一般に切り替える");
    }

    [Fact]
    public static void CodeText_MultiLineStringsAndComments()
    {
        var settings = new Settings();
        // Python の """ の中の行 (本文) で日本語が打てなかった
        Assert.Equal(LineKind.String, CodeText.Classify("def f():\n    \"\"\"\n    ", settings));
        Assert.Equal(LineKind.String, CodeText.Classify("x = '''\nほん", settings));
        Assert.Equal(LineKind.Comment, CodeText.Classify("/*\n  説明", settings));
        Assert.Equal(LineKind.Comment, CodeText.Classify("<!--\n", settings));
        Assert.Equal(LineKind.String, CodeText.Classify("```js\nconst a = ", settings)); // Markdown のコードブロック
        Assert.Equal(LineKind.Code, CodeText.Classify("```\ncode\n```\nx = ", settings));
        // 閉じた後はコード
        Assert.Equal(LineKind.Code, CodeText.Classify("\"\"\"\ndoc\n\"\"\"\nx = ", settings));
        Assert.Equal(LineKind.Code, CodeText.Classify("/* a */\nint x = ", settings));
        // コメント・1 行の文字列の中の """ /* は数えない
        Assert.Equal(LineKind.Code, CodeText.Classify("# \"\"\" in comment\nx = ", settings));
        Assert.Equal(LineKind.Code, CodeText.Classify("s = \"/*\"\nx = ", settings));
    }

    [Fact]
    public static void CodeText_HashBoundariesAcrossLines()
    {
        var settings = new Settings();
        foreach (var terminal in new[] { false, true })
            foreach (var newline in new[] { "\n", "\r\n" })
            {
                // 指令の見出し・診断文にある記号は、次の行のコメント・文字列を開かない。
                foreach (var before in new[] { "#region /*", "#error \"\"\"", "#warning '''", "/* 説明 */ #region /*" })
                    Assert.Equal(LineKind.Code, CodeText.Classify(before + newline + "int x = ", settings, terminal), before);
                Assert.Equal(LineKind.Comment, CodeText.Classify("#define NAME /* 説明" + newline, settings, terminal));
                Assert.Equal(LineKind.Comment, CodeText.Classify("#foo<!--" + newline, settings, terminal));
                Assert.Equal(LineKind.Comment, CodeText.Classify("echo `cmd #region ` /* 説明" + newline + "next", settings, terminal));
                Assert.Equal(LineKind.Code, CodeText.Classify("/* 前の行" + newline + " */ #region 見出し", settings, terminal));
                // 前の行のコメントを閉じた後の #region は行頭の指令ではないので、後ろの /* がコメントを開く。
                Assert.Equal(LineKind.Comment, CodeText.Classify("/* 前の行" + newline + " */ #region /* 説明" + newline, settings, terminal));
                Assert.Equal(LineKind.Code, CodeText.Classify("/* outer" + newline + "/* text */ #region ", settings, terminal));
                Assert.Equal(LineKind.Comment, CodeText.Classify("/* outer" + newline + "/* text */ #region /* open" + newline + "next", settings, terminal));
                // 今の行の /* はコメントでも、実行済みのコマンドから次のプロンプトへは持ち越さない。
                if (terminal)
                {
                    Assert.Equal(LineKind.Comment, CodeText.Classify("echo $# /* 説明", settings, terminal));
                    Assert.Equal(LineKind.Code, CodeText.Classify("echo $# /* 説明" + newline + "$ ", settings, terminal));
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
        Assert.Equal(AppProfile.Code, old.ProfileFor("pwsh.exe"), "ルールが無いコードアプリは既定のルール");
        Assert.Equal(AppProfile.General, old.ProfileFor("chrome.exe"));
    }

    [Fact]
    public static void Issue2106_DefaultAppRulesAddedAfterTheConfigWasCreated_Apply()
    {
        // #2106: v1.5.1 で既定の「コード」に足したターミナルが、v1.5.0 の config.json (既定のルールを保存していた) に入らなかった。
        // v1.5.0 の既定のルールのまま、プロファイルにも同じ一覧がある config.json
        using var directory = new TempDirectory();
        const string rules = """[{ "Process": "Code.exe", "Enabled": true, "Profile": "Code" }, { "Process": "mstsc.exe", "Enabled": false }, { "Process": "line.exe", "Enabled": false }]""";
        var path = directory.Write("config.json", $$"""{ "SettingsVersion": 9, "AppRules": {{rules}}, "Profiles": [{ "Name": "標準", "Values": { "AppRules": {{rules}} } }, { "Name": "仕事", "Values": { "AppRules": {{rules}} } }] }""");
        var loaded = Settings.Load(path);
        foreach (var settings in new[] { loaded, loaded.SwitchProfile("仕事") })
        {
            foreach (var app in new[] { "com.apple.Terminal", "com.mitchellh.ghostty", "ghostty", "konsole" })
                Assert.Equal(AppProfile.Code, settings.ProfileFor(app), app);
            Assert.Equal("line.exe", string.Join(",", settings.AppRules.Select(r => r.Process)), "既定と同じルールは保存しない");
            Assert.True(!settings.IsAppEnabled("mstsc.exe") && !settings.IsAppEnabled("line.exe"));
        }
        Assert.True(!File.ReadAllText(path).Contains("Code.exe", StringComparison.Ordinal), "移行した config.json にも既定のルールを書かない");
    }

    [Fact]
    public static void AppRulesMigratedToV17_KeepTheLastRuleForTheSameApp()
    {
        // 同じアプリのルールは後ろを使う。後ろが既定と同じでも、前の OFF を使わない
        using var directory = new TempDirectory();
        const string rules = """[{ "Process": "Code.exe", "Enabled": false, "Profile": "Code" }, { "Process": " code.exe", "Enabled": true, "Profile": "Code" }]""";
        var path = directory.Write("config.json", $$"""{ "SettingsVersion": 15, "AppRules": {{rules}}, "Profiles": [{ "Name": "標準", "Values": { "AppRules": {{rules}} } }, { "Name": "仕事", "Values": { "AppRules": {{rules}} } }] }""");
        var loaded = Settings.Load(path);
        foreach (var settings in new[] { loaded, loaded.SwitchProfile("仕事") })
        {
            Assert.True(settings.IsAppEnabled("Code.exe"), "後ろの ON を使う");
            Assert.Equal(0, settings.AppRules.Count, "既定と同じルールだけが残ったので保存しない");
        }

        var table = new Settings().AppRulesWithDefaults();
        table.Add(new AppRule { Process = "line.exe", Enabled = false });
        table.Add(new AppRule { Process = "Line.exe" });
        table.Add(new AppRule { Process = "Code.exe", Enabled = false, Profile = AppProfile.Code });
        table.Add(new AppRule { Process = "code.exe", Profile = AppProfile.Code });
        var saved = new Settings { AppRules = Settings.AppRulesToSave(table) }.Normalize();
        Assert.True(saved.IsAppEnabled("Code.exe"), "表でも後ろの行 (既定と同じ) を使う");
        Assert.True(saved.IsAppEnabled("line.exe"), "既定に無いアプリも後ろの行を使う");
    }

    [Fact]
    public static void GameProfileMigratedToV18_BecomesGeneral()
    {
        // 「ゲームでは止める」とアプリの種類「ゲーム」は消した (ゲームは Meltype が判定する)。前の版の値は捨て、種類「ゲーム」は「一般」として読む
        using var directory = new TempDirectory();
        const string values = """
            "StopInGames": false,
            "AppRules": [{ "Process": "mygame.exe", "Profile": "Game", "TextInput": true }],
            "AppKinds": [{ "Name": "ゲームの種類", "Base": "Game", "LiveConversion": false }]
            """;
        // 版 16 以下は、アプリ別設定を読む v17 の移行より前に直す
        foreach (var version in new[] { 15, 17 })
        {
            var path = directory.Write($"config-{version}.json", $$"""{ "SettingsVersion": {{version}}, {{values}}, "Profiles": [{ "Name": "仕事", "Values": { {{values}} } }] }""");
            var loaded = Settings.Load(path);
            foreach (var settings in new[] { loaded, loaded.SwitchProfile("仕事") })
            {
                Assert.Equal(AppProfile.General, settings.ProfileFor("mygame.exe"));
                Assert.True(settings.TreatsAsTextInput("mygame.exe"), $"版 {version}: ほかのアプリ別設定は残す");
                Assert.Equal(AppProfile.General, settings.AppKinds.Single().Base);
            }
            Assert.True(!File.ReadAllText(path).Contains("StopInGames", StringComparison.Ordinal), $"版 {version}: 移した config.json に消した設定を書かない");
            Assert.True(!File.Exists(path + ".broken"), $"版 {version}: 読めないファイルとして退避しない");
        }
    }

    [Fact]
    public static void AppRulesEditedOnScreen_SaveOnlyChangesFromTheDefaults()
    {
        var settings = new Settings { AppRules = [new AppRule { Process = "line.exe", Enabled = false }, new AppRule { Process = "Code.exe", Enabled = false, Profile = AppProfile.Code }] };
        var table = settings.AppRulesWithDefaults();
        Assert.True(table.Any(r => r.Process == "konsole" && r.Profile == AppProfile.Code), "表には既定のルールも出す");
        Assert.True(table.Single(r => r.Process == "Code.exe") is { Enabled: false }, "既定のアプリはユーザーのルールを出す");
        Assert.True(Settings.AppRulesToSave(table).ToHashSet().SetEquals(settings.AppRules), "変えていなければ、保存するルールも変わらない");

        table.RemoveAll(r => r.Process == "konsole");
        Assert.Equal(new AppRule { Process = "konsole" }, Settings.AppRulesToSave(table).Single(r => r.Process == "konsole"), "表から消した既定のアプリは、一般・有効のルールにする");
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
