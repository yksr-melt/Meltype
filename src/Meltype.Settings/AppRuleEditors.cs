// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.ComponentModel;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Meltype.Config;

namespace Meltype.SettingsApp;

/// <summary>
/// アプリ別設定 (<see cref="Settings.AppRules"/>) の表。1 行が 1 つの規則で、
/// 行を変えるたびに表全体を保存する。表には既定のアプリ別設定も並べ、保存するのは既定と違うルールだけ (<see cref="Settings.AppRulesToSave"/>)。
/// </summary>
internal static class AppRuleEditors
{
    public static Editor Rules(EditorContext context)
    {
        var rules = context.Store.Current.AppRulesWithDefaults();
        var kinds = Enum.GetValues<AppProfile>().ToList();
        var commits = Enum.GetValues<CommitMethod>().ToList();
        var table = new Table(["プロセス名", Name(nameof(AppRule.Enabled)), Name(nameof(AppRule.Profile)), Name(nameof(AppRule.Commit)), Name(nameof(AppRule.TextInput))]);
        void Save() => context.Set(Settings.AppRulesToSave(rules.Where(r => r.Process.Trim().Length > 0).Select(r => r with { }).ToList()));
        void AddRow(AppRule rule)
        {
            var kindBox = new ComboBox
            {
                ItemsSource = kinds.Select(k => SettingsCatalog.ChoiceName(typeof(AppProfile), k)).ToList(),
                SelectedIndex = kinds.IndexOf(rule.Profile),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            kindBox.SelectionChanged += (_, _) =>
            {
                rule.Profile = kinds[Math.Max(0, kindBox.SelectedIndex)];
                Save();
            };
            var commit = new ComboBox
            {
                ItemsSource = commits.Select(c => SettingsCatalog.ChoiceName(typeof(CommitMethod), c)).ToList(),
                SelectedIndex = commits.IndexOf(rule.Commit),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            commit.SelectionChanged += (_, _) =>
            {
                rule.Commit = commits[Math.Max(0, commit.SelectedIndex)];
                Save();
            };
            var textInput = new CheckBox { IsChecked = rule.TextInput };
            textInput.IsCheckedChanged += (_, _) =>
            {
                rule.TextInput = textInput.IsChecked == true;
                Save();
            };
            table.AddRow(() =>
            {
                // AppRule は record で値で比べるので、Remove だと値の同じ別の行 (空の行など) を消す
                rules.RemoveAll(r => ReferenceEquals(r, rule));
                Save();
            },
                SettingEditors.Text(rule.Process, text =>
                {
                    rule.Process = text.Trim();
                    Save();
                }),
                SettingEditors.Switch(rule.Enabled, on =>
                {
                    rule.Enabled = on;
                    Save();
                }),
                kindBox, commit, textInput);
        }
        foreach (var rule in rules) AddRow(rule);
        var add = SettingEditors.Button("行を追加", () =>
        {
            var rule = new AppRule();
            rules.Add(rule);
            AddRow(rule);
        });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { add } };
        // プロセス名を知らなくても足せるように、実行中のアプリから選べるようにする。
        // Mac (bundle ID) と Linux (プログラム名) は、窓を持つプロセスを .NET から見分けられないので、手で書く
        if (OperatingSystem.IsWindows())
        {
            var running = new Button { Content = "実行中のアプリから追加…" };
            running.Click += (_, _) =>
            {
                var menu = new MenuFlyout();
                foreach (var name in RunningApps())
                {
                    var item = new MenuItem { Header = name };
                    item.Click += (_, _) =>
                    {
                        if (rules.Any(r => string.Equals(r.Process, name, StringComparison.OrdinalIgnoreCase))) return;
                        var rule = new AppRule { Process = name };
                        rules.Add(rule);
                        AddRow(rule);
                        Save();
                    };
                    menu.Items.Add(item);
                }
                if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "(窓を開いているアプリがありません)", IsEnabled = false });
                menu.ShowAt(running);
            };
            actions.Children.Add(running);
        }
        return new Editor(new StackPanel { Spacing = 8, Children = { Scroll(table), actions } }, Wide: true);
    }

    private static string Name(string property) =>
        typeof(AppRule).GetProperty(property)?.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? property;

    private static SortedSet<string> RunningApps()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in System.Diagnostics.Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle != IntPtr.Zero && process.Id != Environment.ProcessId) names.Add(process.ProcessName + ".exe");
                }
                catch (InvalidOperationException)
                {
                    // 一覧を取ってから終わったプロセス
                }
            }
        }
        return names;
    }

    /// <summary>
    /// 表は列が多く、狭い窓では右の列 (削除など) が窓の外に出る。表だけを横にスクロールできるようにする
    /// (列を縦に積み替えると、行ごとに見出しを繰り返すことになる)。
    /// </summary>
    private static ScrollViewer Scroll(Table table) => new()
    {
        Content = table,
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
    };

    /// <summary>見出しの行と、行ごとの部品と削除のボタン。列の幅は見出しと部品で揃える。</summary>
    private sealed class Table : Grid
    {
        public Table(string[] headers)
        {
            ColumnSpacing = 8;
            RowSpacing = 4;
            ColumnDefinitions.Add(new ColumnDefinition(2, GridUnitType.Star) { MinWidth = 200 });
            for (var i = 1; i < headers.Length; i++) ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var i = 0; i < headers.Length; i++)
            {
                var header = new TextBlock { Text = headers[i], Classes = { "hint" }, Margin = new Thickness(0, 0, 0, 2) };
                SetColumn(header, i);
                Children.Add(header);
            }
        }

        public void AddRow(Action removed, params Control[] cells)
        {
            var row = RowDefinitions.Count;
            RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var remove = new Button { Content = "削除" };
            Control[] all = [.. cells, remove];
            for (var i = 0; i < all.Length; i++)
            {
                all[i].VerticalAlignment = VerticalAlignment.Center;
                SetRow(all[i], row);
                SetColumn(all[i], i);
                Children.Add(all[i]);
            }
            remove.Click += (_, _) =>
            {
                // 消した行は高さ 0 にして残す (行の番号を詰めると、ほかの行の部品の位置を付け替えることになる)
                foreach (var cell in all) Children.Remove(cell);
                RowDefinitions[row].Height = new GridLength(0);
                removed();
            };
        }
    }
}
