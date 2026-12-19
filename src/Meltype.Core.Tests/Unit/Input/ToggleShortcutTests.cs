// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Text.Json.Nodes;
using Meltype.Config;
using Meltype.Input;
using Meltype.Composition;

namespace Meltype.Tests;

/// <summary>入力モード切り替えショートカットの取り込み (Recorder)、キー判定 (Detector)、設定移行とバリデーション。</summary>
public static class ToggleShortcutTests
{
    /// <summary>v6/v7 移行時の解析失敗ログと競合除外のログ・通知は各1回で、保存後の再読み込みでは繰り返さないこと。</summary>
    [Fact]
    public static void Shortcut_LoadReportsLegacyMigrationProblemsExactlyOnce()
    {
        foreach (var version in new[] { 5, 6 })
        {
            using var directory = new TempDirectory();
            var path = directory.Write("config.json", new JsonObject
            {
                ["SettingsVersion"] = version,
                ["ToggleShortcuts"] = new JsonArray(),
                ["ToggleKeyboardShortcuts"] = "UnknownKey; Ctrl+U; Ctrl+Space",
            }.ToJsonString());

            Settings settings = null!;
            var warnings = Meltype.Diagnostics.Log.Capture(() => settings = Settings.Load(path))
                .Where(e => e.Level == Meltype.Diagnostics.LogLevel.Warn).ToArray();
            Assert.Equal(new ToggleShortcut { Key = VirtualKeys.Space, Modifiers = ShortcutModifiers.Control },
                settings.EffectiveToggleShortcuts.Single(), "有効な登録は保存前に残す");
            var exclusion = settings.ShortcutExclusions.Single();
            Assert.Equal(ShortcutValidationError.Conversion, exclusion.Reason);
            Assert.Equal(new ToggleShortcut { Key = 'U', Modifiers = ShortcutModifiers.Control }, exclusion.Shortcut);

            Assert.Equal(1, warnings.Count(e => e.Message.Contains("UnknownKey") && e.Message.Contains("書式")), "解析失敗ログは1回だけ記録する");
            Assert.Equal(1, warnings.Count(e => e.Message.Contains("Conversion")), "除外ログは1回だけ記録する");
            Assert.Equal(2, warnings.Length, "予期しない警告がない");

            var saved = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            Assert.Equal(Settings.CurrentVersion, saved["SettingsVersion"]!.GetValue<int>());
            Assert.True(!File.ReadAllText(path).Contains("ToggleKeyboardShortcuts"), "旧設定を保存しない");
            Settings reloaded = null!;
            var reloadWarnings = Meltype.Diagnostics.Log.Capture(() => reloaded = Settings.Load(path)).Where(e => e.Level == Meltype.Diagnostics.LogLevel.Warn);
            Assert.Equal(settings.EffectiveToggleShortcuts.Single(), reloaded.EffectiveToggleShortcuts.Single());
            Assert.Empty(reloaded.ShortcutExclusions);
            Assert.Empty(reloadWarnings);
        }
    }

    /// <summary>Control の割り当てを入力処理と同じ書式で解釈し、有効な英字の Ctrl および Ctrl+Shift だけを競合とすること。</summary>
    [Fact]
    public static void Shortcut_ControlKeyBindingsUseSharedParsingRules()
    {
        var parsed = ControlKeyBindingParser.Parse(" t = f6; T=F7, y=left\nz=Tab; T=unknown; AA=F8; 1=F9; Q=unknown; broken");
        Assert.Equal(3, parsed.Count);
        Assert.Equal<ControlKeyTarget>(new ControlKeyTarget.Key(VirtualKeys.F7), parsed['T'], "最後の有効な割り当てを優先");
        Assert.Equal<ControlKeyTarget>(new ControlKeyTarget.Key(VirtualKeys.Left), parsed['Y']);
        Assert.Equal<ControlKeyTarget>(new ControlKeyTarget.Key(VirtualKeys.Tab), parsed['Z']);
        var settings = new Settings { ControlKeyBindings = "t=F7; Q=unknown" };
        foreach (var mods in new[] { ShortcutModifiers.Control, ShortcutModifiers.Control | ShortcutModifiers.Shift })
            Assert.Equal(ShortcutValidationError.ControlKeyBinding, ToggleShortcutValidator.Validate(new() { Key = 'T', Modifiers = mods }, settings, []));
        foreach (var mods in new[] { ShortcutModifiers.Alt, ShortcutModifiers.Control | ShortcutModifiers.Alt, ShortcutModifiers.Control | ShortcutModifiers.Win })
            Assert.Equal(ShortcutValidationError.None, ToggleShortcutValidator.Validate(new() { Key = 'T', Modifiers = mods }, settings, []));
        Assert.Equal(ShortcutValidationError.None, ToggleShortcutValidator.Validate(new() { Key = 'Q', Modifiers = ShortcutModifiers.Control }, settings, []), "不正な割り当ては競合にしない");
        settings.ControlKeyBindings = "";
        Assert.Equal(ShortcutValidationError.None, ToggleShortcutValidator.Validate(new() { Key = 'T', Modifiers = ShortcutModifiers.Control }, settings, []), "割り当てを消すと登録できる");
    }

    /// <summary>設定読み込みで Control の競合を除外して理由を報告し、編集中は報告しないこと。</summary>
    [Fact]
    public static void Shortcut_ControlKeyBindingsConflictsOnLoad()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("config.json", """
            {"SettingsVersion":6,"ControlKeyBindings":"T=F7","ToggleShortcuts":[],"ToggleKeyboardShortcuts":"Ctrl+T; Ctrl+Space"}
            """);
        var settings = Settings.Load(path);
        Assert.Single(settings.EffectiveToggleShortcuts);
        Assert.Equal(ShortcutValidationError.ControlKeyBinding, settings.ShortcutExclusions.Single().Reason);
        Assert.True(settings.ShortcutExclusions.Single().LogMessage.Contains("Control キーの割り当て"), "ログに競合元を示す");
        Assert.Empty(Settings.Load(path).ShortcutExclusions);
        var edited = new Settings { ControlKeyBindings = "T=F7", ToggleShortcuts = [new() { Key = 'T', Modifiers = ShortcutModifiers.Control }] }.Normalize(reportShortcutExclusions: false);
        Assert.Empty(edited.EffectiveToggleShortcuts);
        Assert.Empty(edited.ShortcutExclusions);
    }

    /// <summary>旧設定から移行した競合キーは保存前に除外し、再読み込みで同じ除外を通知しないこと。</summary>
    [Fact]
    public static void Shortcut_MigrationSavesNormalizedKeysBeforeReload()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("config.json", """
            {"SettingsVersion":6,"ToggleShortcuts":[],
             "ToggleKeyboardShortcuts":"Ctrl+Space; Ctrl+U; Space; Henkan"}
            """);
        var settings = Settings.Load(path);
        Assert.Equal(2, settings.EffectiveToggleShortcuts.Count, "有効な Ctrl+Space と Henkan だけ残す");
        var exclusions = settings.ShortcutExclusions;
        Assert.Equal(2, exclusions.Count, "初回だけ競合を通知する");
        Assert.True(exclusions.Any(e => e.Reason == ShortcutValidationError.Conversion)
            && exclusions.Any(e => e.Reason == ShortcutValidationError.UnmodifiedKey), "各除外理由を保持する");
        var saved = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.Equal(Settings.CurrentVersion, saved["SettingsVersion"]!.GetValue<int>());
        Assert.Equal(2, saved["ToggleShortcuts"]!.AsArray().Count, "ファイルにも除外済みの一覧を保存する");
        Assert.True(!saved.ContainsKey("ToggleKeyboardShortcuts"), "旧項目を保存しない");
        var reloaded = Settings.Load(path);
        Assert.Equal(2, reloaded.EffectiveToggleShortcuts.Count);
        Assert.Empty(reloaded.ShortcutExclusions);
    }

    /// <summary>旧追加キーを既存一覧へ重複なく移行し、旧項目を保存せず、再読み込みでも登録を増やさないこと。</summary>
    [Fact]
    public static void Shortcut_LegacyAdditionalKeysMigrateOnLoad()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("config.json", """
            {"SettingsVersion":6,"ToggleShortcuts":[{"Key":32,"Modifiers":2}],
             "ToggleKeyboardShortcuts":"Ctrl+Space; Alt+Backquote; Ctrl+Shift+Win+K"}
            """);
        var settings = Settings.Load(path);
        Assert.Equal(3, settings.EffectiveToggleShortcuts.Count);
        Assert.True(settings.EffectiveToggleShortcuts.Any(s => s.Key == 'K' && s.Modifiers == (ShortcutModifiers.Control | ShortcutModifiers.Shift | ShortcutModifiers.Win)), "全修飾キーを移行");
        Assert.True(!File.ReadAllText(path).Contains("ToggleKeyboardShortcuts"), "移行時の保存先も新一覧のみ");
        Assert.Equal(3, Settings.Load(path).EffectiveToggleShortcuts.Count, "再読み込みは冪等");
        File.WriteAllText(path, """{"SettingsVersion":7,"ToggleShortcuts":[],"ToggleKeyboardShortcuts":"Ctrl+Space"}""");
        settings = Settings.Load(path);
        Assert.Equal(1, settings.EffectiveToggleShortcuts.Count, "現行バージョンでも旧項目を読み込む");
        Assert.True(!settings.ToJson().Contains("ToggleKeyboardShortcuts"), "旧項目は出力しない");
        Assert.Equal(0, new Settings { ToggleShortcuts = [], LegacyToggleKeyboardShortcuts = "" }.Normalize().EffectiveToggleShortcuts.Count, "明示的な空一覧を維持");
        Assert.Equal(3, new Settings { LegacyToggleKeyboardShortcuts = "Ctrl+Space" }.Normalize().EffectiveToggleShortcuts.Count, "未設定では既定キーに追加");
    }

    /// <summary>編集中も既存どおりキーや数値を正規化するが除外は報告せず、通常の読み込みでは報告すること。</summary>
    [Fact]
    public static void Shortcut_EditNormalizationSuppressesOnlyExclusionReports()
    {
        var settings = new Settings { ToggleShortcuts = [new() { Key = 65 }, new() { Key = 66 }, new() { Key = 32, Modifiers = ShortcutModifiers.Control }] };
        var edited = settings.Clone().Normalize(reportShortcutExclusions: false);
        Assert.Equal(1, edited.EffectiveToggleShortcuts.Count, "キーの正規化は既存どおり");
        Assert.Empty(edited.ShortcutExclusions);
        settings.Normalize();
        Assert.Equal(1, settings.EffectiveToggleShortcuts.Count, "通常の読み込みでは除外する");
        Assert.Equal(2, settings.ShortcutExclusions.Count, "通常の除外は報告する");
    }

    /// <summary>設定の読み込みで除外したキーと理由を保持し、正規化済みの設定では再通知しないこと。</summary>
    [Fact]
    public static void Shortcut_ExclusionsSurviveLoad()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("config.json", "{\"SettingsVersion\":6,\"ToggleShortcuts\":[{\"Key\":65},{\"Key\":66},{\"Key\":32,\"Modifiers\":2}]}");
        var settings = Settings.Load(path);
        var exclusions = settings.ShortcutExclusions;
        Assert.Equal(2, exclusions.Count);
        Assert.True(exclusions.All(e => e.Reason == ShortcutValidationError.UnmodifiedKey), "理由を保持");
        Assert.True(exclusions[0].LogMessage.Contains("Key=65") && exclusions[0].LogMessage.Contains("UnmodifiedKey"), "キーと理由を警告ログへ記録");
        Assert.Empty(settings.Clone().Normalize().ShortcutExclusions);
    }

    /// <summary>不正・重複・既存操作との衝突を理由ごとに記録し、通知情報は一度だけ取り出せ、有効な登録や空の一覧では警告しないこと。</summary>
    [Fact]
    public static void Shortcut_ExclusionsReportReasonsAndConsumeOnce()
    {
        var normalized = new Settings { ToggleShortcuts = [null!, new() { Key = 32, Modifiers = ShortcutModifiers.Control }, new() { Key = 32, Modifiers = ShortcutModifiers.Control }, new() { Key = 65 }, new() { Key = 85, Modifiers = ShortcutModifiers.Control }] }.Clone().Normalize();
        var exclusions = normalized.ShortcutExclusions;
        Assert.Equal(4, exclusions.Count);
        Assert.Equal(ShortcutValidationError.Invalid, exclusions[0].Reason);
        Assert.Equal(ShortcutValidationError.Duplicate, exclusions[1].Reason);
        Assert.Equal(ShortcutValidationError.UnmodifiedKey, exclusions[2].Reason);
        Assert.Equal(ShortcutValidationError.Conversion, exclusions[3].Reason);
        Assert.Empty(normalized.Normalize().ShortcutExclusions);
        Assert.Empty(new Settings().Normalize().ShortcutExclusions);
        Assert.Empty(new Settings { ToggleShortcuts = [] }.Normalize().ShortcutExclusions);
    }

    /// <summary>IME が登録キーを文字切り替えとして送った場合、セッションは確定せず日本語／英字を往復すること。</summary>
    [Fact]
    public static void Shortcut_ImeTextToggleKeepsCompositionUncommitted()
    {
        var session = new TestSession(() => new Settings { LiveConversion = false });
        SessionResult? last = null;
        foreach (var c in "nihongo") last = session.HandleKey(char.ToUpperInvariant(c), c, false, false, false, false);
        var japanese = last!.View!.Text;
        var english = session.HandleKey(VirtualKeys.Kanji, null, false, false, false, false);
        Assert.Equal("nihongo", english.View!.Text);
        Assert.Equal(0, english.Commits.Count, "確定しない");
        var restored = session.HandleKey(VirtualKeys.Kanji, null, false, false, false, false);
        Assert.Equal(japanese, restored.View!.Text);
        Assert.True(session.IsComposing && !session.Direct, "未確定状態と入力モードを維持");
    }

    /// <summary>半角/全角の複数のキーコードは同じ割り当てに一致し、バッククォートや余分な修飾キーを含む操作とは一致しないこと。</summary>
    [Fact]
    public static void Shortcut_MatchesNormalizedKeysAndExactModifiers()
    {
        var half = new ToggleShortcut { Key = 0x19 };
        foreach (var vk in new[] { 0x19, 0xF3, 0xF4 }) Assert.True(half.Matches(vk, 0), "半角/全角の別コード");
        Assert.True(!half.Matches(0xF3, ShortcutModifiers.Control), "余分な修飾キー");
        var grave = new ToggleShortcut { Key = 0xC0, Modifiers = ShortcutModifiers.Alt };
        Assert.True(grave.Matches(0xC0, ShortcutModifiers.Alt), "仮想キー");
        foreach (var vk in new[] { 0x19, 0xF3, 0xF4 })
            Assert.True(!grave.Matches(vk, ShortcutModifiers.Alt), "JIS 半角/全角は別の割り当て");
        Assert.True(!grave.Matches(0xC0, ShortcutModifiers.Alt | ShortcutModifiers.Control), "AltGr を除く");
    }

    /// <summary>設定の保存・読み込み、空リスト設定が正しく保持されること。</summary>
    [Fact]
    public static void Shortcut_SettingsPreserveLegacyAndEmpty()
    {
        var legacy = new Settings().Normalize();
        Assert.True(legacy.EffectiveToggleShortcuts.Any(b => b.Key == 0x19), "未設定なら初期登録を使用");
        var empty = new Settings { ToggleShortcuts = [] }.Normalize();
        Assert.Equal(0, empty.EffectiveToggleShortcuts.Count, "削除した初期登録を復活させない");
        var settings = new Settings { ToggleShortcuts = [new() { Key = 0x20, Modifiers = ShortcutModifiers.Control }] }.Normalize();
        var clone = settings.Clone(); clone.ToggleShortcuts!.Clear();
        Assert.Equal(1, settings.EffectiveToggleShortcuts.Count, "独立した複製");
        using var directory = new TempDirectory();
        var path = directory.File("config.json");
        settings.Save(path);
        Assert.Equal(settings.EffectiveToggleShortcuts[0], Settings.Load(path).EffectiveToggleShortcuts[0], "保存・読み込み");
        empty.Save(path);
        Assert.Equal(0, Settings.Load(path).EffectiveToggleShortcuts.Count, "空の保存・読み込み");
        File.WriteAllText(path, "{\"SettingsVersion\":5,\"HankakuTogglesKeyboard\":false}");
        Assert.Equal(0, Settings.Load(path).EffectiveToggleShortcuts.Count, "旧ファイルの OFF を維持");
        Assert.Equal(0, Settings.Load(path).EffectiveToggleShortcuts.Count, "移行保存後も OFF を維持");
        File.WriteAllText(path, "{\"SettingsVersion\":5,\"HankakuTogglesKeyboard\":true}");
        Assert.Equal(2, Settings.Load(path).EffectiveToggleShortcuts.Count, "旧ファイルの ON は初期登録へ移行");
        File.WriteAllText(path, "{\"SettingsVersion\":5,\"HankakuTogglesKeyboard\":true,\"ToggleShortcuts\":[]}");
        Assert.Equal(0, Settings.Load(path).EffectiveToggleShortcuts.Count, "保存済みの空の一覧を優先");
        File.WriteAllText(path, "{\"SettingsVersion\":5,\"HankakuTogglesKeyboard\":false,\"ToggleShortcuts\":[{\"Key\":32,\"Modifiers\":2}]}");
        Assert.Equal(0x20, Settings.Load(path).EffectiveToggleShortcuts[0].Key, "保存済みの登録を優先");
    }

    /// <summary>config.json に負の値や重複、不正な修飾キーが含まれていても、Normalize で安全に除外・標準化されること。</summary>
    [Fact]
    public static void Shortcut_NormalizesMalformedBindings()
    {
        var settings = new Settings { ToggleShortcuts = [new() { Key = -1 }, new() { Key = 0xF3 }, new() { Key = 0xF4 }, new() { Key = 0x19, Modifiers = ShortcutModifiers.Control }, new() { Key = 0xA4 }, new() { Key = 0xA4, Modifiers = ShortcutModifiers.Shift }] }.Normalize();
        Assert.Equal(1, settings.EffectiveToggleShortcuts.Count, "無効・重複を除く");
        Assert.Equal(0x19, settings.EffectiveToggleShortcuts[0].Key, "標準化");
    }

    /// <summary>既存の変換操作 (F6〜F10, Ctrl+U, 変換キー等) と衝突するキーが、設定の読み込み時に除外されること。</summary>
    [Fact]
    public static void Shortcut_CoreRejectsConflicts()
    {
        var valid = new ToggleShortcut { Key = 0x20, Modifiers = ShortcutModifiers.Control };
        var settings = new Settings
        {
            ToggleShortcuts =
            [
                new() { Key = 0x75 }, new() { Key = 0x79, Modifiers = ShortcutModifiers.Shift },
                new() { Key = 0x55, Modifiers = ShortcutModifiers.Control },
                new() { Key = 0x41 }, valid, valid,
            ],
        }.Normalize();
        Assert.Equal(1, settings.EffectiveToggleShortcuts.Count, "Core で衝突と重複を除外");
        Assert.Equal(valid, settings.EffectiveToggleShortcuts[0]);
    }

    /// <summary>文字入力・編集用の単独キーと Shift のみの組み合わせを拒否し、IME 用キーと Ctrl+Space は維持する。</summary>
    [Fact]
    public static void Shortcut_RejectsUnmodifiedTextAndEditingKeys()
    {
        foreach (var mods in new[] { ShortcutModifiers.None, ShortcutModifiers.Shift })
            foreach (var key in new[] { 0x20, 0x0D, 0x1B, 0x41, 0x30, 0x09, 0x08, 0x25, 0x2E, 0xC0, 0x70 })
            {
                // Shift+Space だけは #1033 で切り替えキーにできる (Shortcut_ShiftSpaceIsAllowed... を参照)。
                if (mods == ShortcutModifiers.Shift && key == 0x20) continue;
                var binding = new ToggleShortcut { Key = key, Modifiers = mods };
                Assert.Equal(ShortcutValidationError.UnmodifiedKey, ToggleShortcutValidator.Validate(binding, new Settings(), []));
                Assert.Equal(0, new Settings { ToggleShortcuts = [binding] }.Normalize().EffectiveToggleShortcuts.Count, "読み込み時も通常入力を奪わない");
            }
        // 半角/全角・CapsLock・英数・カタカナ/ひらがな (US キーボードで CapsLock を割り当て直したもの)・変換・無変換
        foreach (var key in new[] { 0x19, 0xF3, 0xF4, 0x14, 0xF0, 0xF2, 0x1C, 0x1D })
            foreach (var mods in new[] { ShortcutModifiers.None, ShortcutModifiers.Shift })
                Assert.Equal(ShortcutValidationError.None, ToggleShortcutValidator.Validate(new() { Key = key, Modifiers = mods }, new Settings(), []));
        Assert.Equal(ShortcutValidationError.None, ToggleShortcutValidator.Validate(
            new() { Key = 0x20, Modifiers = ShortcutModifiers.Control }, new Settings(), []));
    }

    /// <summary>修飾キーの組み合わせごとに、切り替えキーに登録できるか・拒否する理由。読み込み時も同じ規則で残す・除外する。</summary>
    [Fact]
    public static void Shortcut_ValidatesModifierCombinations()
    {
        (int Key, ShortcutModifiers Modifiers, ShortcutValidationError Expected)[] cases =
        [
            ('A', ShortcutModifiers.None, ShortcutValidationError.UnmodifiedKey),
            ('A', ShortcutModifiers.Shift, ShortcutValidationError.UnmodifiedKey),
            ('1', ShortcutModifiers.Shift, ShortcutValidationError.UnmodifiedKey),
            ('B', ShortcutModifiers.Control, ShortcutValidationError.None),
            ('A', ShortcutModifiers.Alt, ShortcutValidationError.None),
            ('K', ShortcutModifiers.Control | ShortcutModifiers.Shift, ShortcutValidationError.None),
            (VirtualKeys.Space, ShortcutModifiers.None, ShortcutValidationError.UnmodifiedKey),
            (VirtualKeys.Space, ShortcutModifiers.Shift, ShortcutValidationError.None),
            (VirtualKeys.Space, ShortcutModifiers.Control, ShortcutValidationError.None),
            (ToggleShortcut.CapsLock, ShortcutModifiers.None, ShortcutValidationError.None),
            (ToggleShortcut.CapsLock, ShortcutModifiers.Control, ShortcutValidationError.None),
            (VirtualKeys.NonConvert, ShortcutModifiers.None, ShortcutValidationError.None),
            (VirtualKeys.NonConvert, ShortcutModifiers.Shift, ShortcutValidationError.None),
            (VirtualKeys.NonConvert, ShortcutModifiers.Control, ShortcutValidationError.None),
            (0x7C, ShortcutModifiers.None, ShortcutValidationError.None), // F13
            (0x87, ShortcutModifiers.Shift, ShortcutValidationError.None), // Shift+F24
            (0x7C, ShortcutModifiers.Alt, ShortcutValidationError.None), // Alt+F13
            (0x7B, ShortcutModifiers.None, ShortcutValidationError.UnmodifiedKey), // F12
            (0x75, ShortcutModifiers.None, ShortcutValidationError.FunctionKey), // F6
            (0x79, ShortcutModifiers.Shift, ShortcutValidationError.FunctionKey), // Shift+F10
            (0x77, ShortcutModifiers.Control | ShortcutModifiers.Shift, ShortcutValidationError.None), // Ctrl+Shift+F8
            (0x76, ShortcutModifiers.Win, ShortcutValidationError.None), // Win+F7
            ('H', ShortcutModifiers.Control, ShortcutValidationError.Conversion),
            ('U', ShortcutModifiers.Control | ShortcutModifiers.Shift, ShortcutValidationError.Conversion),
            ('P', ShortcutModifiers.Control | ShortcutModifiers.Alt, ShortcutValidationError.None),
            ('O', ShortcutModifiers.Control | ShortcutModifiers.Win, ShortcutValidationError.None),
        ];
        foreach (var (key, modifiers, expected) in cases)
        {
            var shortcut = new ToggleShortcut { Key = key, Modifiers = modifiers };
            Assert.Equal(expected, ToggleShortcutValidator.Validate(shortcut, new Settings(), []), $"{modifiers}+0x{key:X2}");
            Assert.Equal(expected == ShortcutValidationError.None ? 1 : 0,
                new Settings { ToggleShortcuts = [shortcut] }.Normalize().EffectiveToggleShortcuts.Count, $"{modifiers}+0x{key:X2} の読み込み");
        }
    }

    /// <summary>Windows の操作に使うキー (Alt+Tab、Win+L 等) を理由に登録を拒否せず、割り当てを維持すること。</summary>
    [Fact]
    public static void Shortcut_OsShortcutsAreAllowed()
    {
        var bindings = new List<ToggleShortcut>
        {
            new() { Key = 0x09, Modifiers = ShortcutModifiers.Alt },
            new() { Key = 0x09, Modifiers = ShortcutModifiers.Win },
            new() { Key = 0x2E, Modifiers = ShortcutModifiers.Control | ShortcutModifiers.Alt },
            new() { Key = 0x4C, Modifiers = ShortcutModifiers.Win },
        };
        var settings = new Settings { ToggleShortcuts = bindings }.Normalize();
        Assert.Equal(bindings.Count, settings.EffectiveToggleShortcuts.Count, "OS 操作を理由に除外しない");
        foreach (var binding in bindings)
            Assert.Equal(ShortcutValidationError.None, ToggleShortcutValidator.Validate(binding, settings, []));
    }

    /// <summary>旧設定の OFF は空、ON は 2 つの初期登録へ移行し、明示された空の一覧は維持すること。</summary>
    [Fact]
    public static void Shortcut_LegacyMigrationPreservesDisabledAndExplicitBindings()
    {
        foreach (var enabled in new[] { false, true })
        {
            var settings = new Settings { SettingsVersion = 5, LegacyHankaku = enabled };
            Assert.True(settings.Migrate(), "v6 に移行");
            Assert.Equal(enabled ? 2 : 0, settings.Normalize().EffectiveToggleShortcuts.Count, "通常設定の ON/OFF を維持");
            Assert.True(settings.LegacyHankaku is null, "移行後は旧値を破棄");
            Assert.True(!settings.ToJson().Contains("HankakuTogglesKeyboard"), "旧項目は保存しない");
            Assert.True(!settings.Migrate(), "移行は一度だけ");
        }
        var empty = new Settings { SettingsVersion = 5, ToggleShortcuts = [] };
        empty.Migrate();
        Assert.Equal(0, empty.Normalize().EffectiveToggleShortcuts.Count, "空を維持");
    }

    /// <summary>
    /// #1033: Shift+Space は入力モード切り替えキーにでき、ほかの Shift だけのキーは今までどおり外すこと。
    /// 設定「Shift + Space で半角スペース」が ON のときは、無変換 / 変換 と同じく競合として外す。
    /// </summary>
    [Fact]
    public static void Shortcut_ShiftSpaceIsAllowedAndConflictsWithTheHalfWidthSetting()
    {
        var settings = new Settings();
        var shiftSpace = new ToggleShortcut { Key = VirtualKeys.Space, Modifiers = ShortcutModifiers.Shift };

        Assert.Equal(ShortcutValidationError.None, ToggleShortcutValidator.Validate(shiftSpace, settings, []),
            "Shift+Space は切り替えキーにできる");
        Assert.Equal(ShortcutValidationError.UnmodifiedKey,
            ToggleShortcutValidator.Validate(new() { Key = 'A', Modifiers = ShortcutModifiers.Shift }, settings, []),
            "Shift+英字は文字の入力に使うので外す");
        Assert.Equal(ShortcutValidationError.UnmodifiedKey,
            ToggleShortcutValidator.Validate(new() { Key = '1', Modifiers = ShortcutModifiers.Shift }, settings, []),
            "Shift+数字も外す");
        Assert.Equal(ShortcutValidationError.UnmodifiedKey,
            ToggleShortcutValidator.Validate(new() { Key = VirtualKeys.Space, Modifiers = ShortcutModifiers.None }, settings, []),
            "Space だけは切り替えにしない");
        Assert.Equal(ShortcutValidationError.None,
            ToggleShortcutValidator.Validate(new() { Key = VirtualKeys.Space, Modifiers = ShortcutModifiers.Control }, settings, []),
            "Ctrl+Space は今までどおり");

        settings.SpaceWidth = SpaceWidth.HalfWidth;
        Assert.Equal(ShortcutValidationError.ShiftSpaceHalfWidth, ToggleShortcutValidator.Validate(shiftSpace, settings, []),
            "設定「スペースの幅」が「半角」なら競合として外す");
        Assert.Equal(ShortcutValidationError.None,
            ToggleShortcutValidator.Validate(new() { Key = VirtualKeys.Space, Modifiers = ShortcutModifiers.Control }, settings, []),
            "Shift+Space 以外は半角スペースの設定と競合しない");
    }

    /// <summary>#1033: 旧設定の "Shift+Space" が読み込み時の移行で残り、除外されないこと。</summary>
    [Fact]
    public static void Shortcut_LegacyShiftSpaceSurvivesMigration()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("config.json", """
            {"SettingsVersion":6,"ToggleShortcuts":[],"ToggleKeyboardShortcuts":"Shift+Space"}
            """);
        var settings = Settings.Load(path);
        Assert.Equal(1, settings.EffectiveToggleShortcuts.Count, "旧設定の Shift+Space を残す");
        Assert.Equal(VirtualKeys.Space, settings.EffectiveToggleShortcuts[0].Key);
        Assert.Equal(ShortcutModifiers.Shift, settings.EffectiveToggleShortcuts[0].Modifiers);
        Assert.Empty(settings.ShortcutExclusions);
    }
}
