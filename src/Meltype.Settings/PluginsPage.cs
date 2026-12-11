// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Meltype.Config;
using Meltype.Conversion.Utility;

namespace Meltype.SettingsApp;

/// <summary>
/// プラグイン (データフォルダーの plugins/*.js): プラグインの説明・求める許可と設定を出し、許可と設定の値を plugins/settings.json に保存する。
/// 許可はプラグインからは出せない (プラグインは settings.json を書けない) ので、打った文字を読む・LAN に問い合わせるのは、ここで許可したプラグインだけになる。
/// 入力している Meltype は、settings.json が変わったら 1 秒ほどでプラグインを読み直す。
/// </summary>
internal static class PluginsPage
{
    public const string Title = "プラグイン";

    private static readonly Dictionary<string, (string Label, string Warning)> Permissions = new()
    {
        [PluginManifest.Input] = ("打った文字をすべて読み、キーと確定する文字を変える",
            "このプラグインは、打った文字をすべて読めます (パスワード欄とシークレットウィンドウなどを除く)。読んだ文字をインターネットに送ることもできます。\n\n信頼できるプラグインだけを許可してください。"),
        [PluginManifest.Lan] = ("LAN (ルーター・NAS など) に問い合わせる",
            "このプラグインは、LAN の機器 (ルーター・NAS・プリンターなど) に問い合わせられるようになります。\n\n信頼できるプラグインだけを許可してください。"),
    };

    public static Control Build(Window owner)
    {
        var directory = Path.Combine(AppPaths.DataDirectory, "plugins");
        var message = Pages.Message();
        Dictionary<string, PluginConfig> configs = [];
        try
        {
            configs = PluginConfig.Read(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Pages.Show(message, $"{PluginConfig.FileName} を読めませんでした (保存すると、許可と設定をやり直します): {ex.Message}", error: true);
        }

        // ほかのプラグインの許可・設定は、読み直したファイルのものを残す
        void Save(string name, Func<PluginConfig, PluginConfig> change)
        {
            try
            {
                Dictionary<string, PluginConfig> current;
                try
                {
                    current = PluginConfig.Read(directory);
                }
                catch (JsonException)
                {
                    current = [];
                }
                current[name] = change(current.GetValueOrDefault(name) ?? new());
                PluginConfig.Write(directory, current);
                Pages.Show(message, "");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Pages.Show(message, $"保存できませんでした: {ex.Message}", error: true);
            }
        }

        var folder = new SelectableTextBlock { Text = directory, FontFamily = "monospace" };
        var open = SettingEditors.Button("フォルダーを開く", async () =>
        {
            Directory.CreateDirectory(directory);
            if (!await owner.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(directory))) Pages.Show(message, "フォルダーを開けませんでした。", error: true);
        });
        IEnumerable<string> paths = Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*.js").Order(StringComparer.Ordinal) : [];
        List<Control> cards = [.. paths.Select(path => Card(owner, path, configs.GetValueOrDefault(Path.GetFileName(path)), Save))];
        if (cards.Count == 0) cards.Add(Pages.Hint("プラグインはありません。"));
        return Pages.Layout(Title,
            "plugins フォルダーに置いた JavaScript のファイル (*.js) です。プラグインは Meltype とは別のプロセスで動き、ほかのプログラムを動かす・ファイルを書き換える・消すことはできません。" +
            "打った文字を読む・LAN に問い合わせるには、ここで許可します。書き方は docs/PLUGINS.md にあります。",
            [Pages.Row(folder, open), message, .. cards]);
    }

    /// <summary>プラグイン 1 つ: 名前と説明、求める許可のスイッチ、設定の部品。</summary>
    private static Border Card(Window owner, string path, PluginConfig? config, Action<string, Func<PluginConfig, PluginConfig>> save)
    {
        var name = Path.GetFileName(path);
        PluginManifest manifest;
        try
        {
            manifest = PluginManifest.Read(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            var error = Pages.Message();
            Pages.Show(error, $"読めません: {ex.Message}", error: true);
            return Pages.Card(Pages.Heading(name), error);
        }
        var parts = new List<Control> { Pages.Heading(manifest.Name is { } title ? $"{title} ({name})" : name) };
        if (manifest.Description is { } description) parts.Add(Pages.Hint(description));
        foreach (var permission in manifest.Permissions)
            parts.Add(Labeled(Permissions[permission].Label, Permission(owner, name, permission, config?.Allowed.Contains(permission) == true, save)));
        foreach (var setting in manifest.Settings)
        {
            parts.Add(Labeled(setting.Label ?? setting.Key, Editor(setting, setting.ValueOf(config?.Values.GetValueOrDefault(setting.Key)),
                value => save(name, c => c with { Values = new(c.Values) { [setting.Key] = value } }))));
            if (setting.Description is { } hint) parts.Add(Pages.Hint(hint));
        }
        if (parts.Count == 1) parts.Add(Pages.Hint("許可も設定も要らないプラグインです。"));
        return Pages.Card([.. parts]);
    }

    /// <summary>許可のスイッチ。ON にするときは、何ができるようになるかを出して確かめる。</summary>
    private static ToggleSwitch Permission(Window owner, string name, string permission, bool allowed, Action<string, Func<PluginConfig, PluginConfig>> save)
    {
        ToggleSwitch? toggle = null;
        async Task Changed(bool on)
        {
            if (on && !await Dialogs.Ask(owner, $"プラグイン {name} を許可する", Permissions[permission].Warning, ok: "許可する"))
            {
                // OFF に戻すと、もう一度 Changed(false) が来る
                toggle!.IsChecked = false;
                return;
            }
            save(name, c => c with { Allowed = on ? [.. c.Allowed.Append(permission).Distinct()] : [.. c.Allowed.Where(p => p != permission)] });
        }
        toggle = SettingEditors.Switch(allowed, on => _ = Changed(on));
        return toggle;
    }

    /// <summary>設定の種類に合わせた部品。変えたら値を changed に渡す。</summary>
    private static Control Editor(PluginSetting setting, JsonElement value, Action<JsonElement> changed)
    {
        switch (setting.Type)
        {
            case PluginSetting.Boolean:
                return SettingEditors.Switch(value.GetBoolean(), on => changed(PluginSetting.Of(on)));
            case PluginSetting.Number:
                var number = new NumericUpDown { Value = value.GetDecimal(), FormatString = "0.##", MinWidth = 140 };
                number.ValueChanged += (_, e) =>
                {
                    if (e.NewValue is { } next) changed(PluginSetting.Of(next));
                };
                return number;
            case PluginSetting.Choice:
                var choices = new ComboBox { ItemsSource = setting.Choices, SelectedItem = value.GetString(), MinWidth = 200 };
                choices.SelectionChanged += (_, _) =>
                {
                    if (choices.SelectedItem is string chosen) changed(PluginSetting.Of(chosen));
                };
                return choices;
            default:
                return SettingEditors.Text(value.GetString() ?? "", text => changed(PluginSetting.Of(text)));
        }
    }

    private static DockPanel Labeled(string label, Control editor)
    {
        editor.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(editor, Dock.Right);
        row.Children.Add(editor);
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        return row;
    }
}
