// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Automation;
using Avalonia.Media;
using Meltype.Config;

namespace Meltype.SettingsApp;

/// <summary>
/// 設定の項目を、1 項目 1 枚のカードで縦に並べる (名前と説明が左、部品が右。表は名前の下に幅いっぱい)。
/// 細かい項目のまとまり (<see cref="Groups"/>) は、ページには 1 枚のカードだけを置き、押すとまとまりのページ (<see cref="GroupPage"/>) に移る。
/// </summary>
internal static class SettingsPage
{
    private sealed record Group(string Title, string Description, string[] Properties);

    /// <summary>
    /// ページを短くするために、まとまりのページに分ける項目。同じことの細かい設定・使う人の少ない設定をまとめる。
    /// カードはまとまりの最初の項目の位置に置く。検索の結果には、まとめずにそのまま出す (どこにあるかを探させない)。
    /// </summary>
    private static readonly Group[] Groups =
    [
        new("コードのコメント", "種類「コード」のアプリで、日本語を判定するコメントの記号です。",
            [nameof(Settings.CodeCommentSlash), nameof(Settings.CodeCommentBlock), nameof(Settings.CodeCommentHash), nameof(Settings.CodeCommentDash), nameof(Settings.CodeCommentHtml), nameof(Settings.CodeCommentRem)]),
        new("Zenzai の詳しい設定", "llama-server・モデル・GPU。通常は空のままで使えます。",
            [nameof(Settings.ZenzaiServerPath), nameof(Settings.ZenzaiModelPath), nameof(Settings.ZenzaiDevice)]),
        new("文節の操作", "文節に分けて変換しているときのキーの動きです。",
            [nameof(Settings.EscRevertsSelectedClause), nameof(Settings.FunctionKeysAffectSelectedClause), nameof(Settings.AtokConversionKeys), nameof(Settings.PartialCommit), nameof(Settings.ConversionStartsAtLastClause)]),
        new("Control キーの割り当て", "入力中の Ctrl + 英字で使うキーです。",
            [nameof(Settings.ControlKeys), nameof(Settings.ControlKeyBindings)]),
        new("入力モードの表示の色", "「あ」「A」の色を変えます。",
            [nameof(Settings.ModeIndicatorJapaneseColor), nameof(Settings.ModeIndicatorDirectColor), nameof(Settings.ModeIndicatorTextColor)]),
        new("変換ボックスのカスタムの色", "「変換ボックスの色」をカスタムにしたときの色です。",
            [nameof(Settings.CompositionCustomBackColor), nameof(Settings.CompositionCustomTextColor)]),
        new("アプリ別設定", "アプリごとに ON/OFF と種類 (一般・コード・ゲーム) を決めます。",
            [nameof(Settings.AppRules), nameof(Settings.AppKinds)]),
    ];

    /// <param name="openGroup">まとまりのカードを押したときに、その名前で呼ぶ。null なら検索の結果 (いくつもの分類の一部) で、まとめずに並べ、分類ごとの「既定値に戻す」も出さない。</param>
    public static Control Build(IEnumerable<(string Category, IReadOnlyList<SettingItem> Items)> groups, SettingsStore store, Window owner, Action<string>? openGroup)
    {
        var search = openGroup is null;
        var page = new StackPanel { Spacing = 4, Classes = { "page" } };
        var first = true;
        foreach (var (category, items) in groups)
        {
            var header = Pages.Header(category);
            // 検索の結果の 2 つ目からの分類は、前の分類と間を空ける
            if (!first) header.Margin = new Thickness(0, 24, 0, 8);
            page.Children.Add(header);
            page.Children.Add(Cards(items, store, owner, openGroup, profileNote: first));
            first = false;
            if (!search) page.Children.Add(ResetButton(category, items, store, owner));
        }
        return page;
    }

    /// <summary>項目のカードを縦に並べる。設定以外のページ (<see cref="Pages"/>) の上にも置く。openGroup があれば <see cref="Groups"/> の項目を 1 枚にまとめる。</summary>
    public static StackPanel Cards(IEnumerable<SettingItem> items, SettingsStore store, Window owner, Action<string>? openGroup, bool profileNote = true)
    {
        var cards = new StackPanel { Spacing = 8 };
        // 値はトレイで選んだプロファイルにも入るので、プロファイルを使い分けている人には、どれを変えているかを出す
        if (profileNote && store.Current.Profiles.Count > 1)
            cards.Children.Add(new TextBlock { Text = $"プロファイル「{store.Current.ActiveProfile}」の値を変えています。", Classes = { "hint" }, Margin = new Thickness(0, 0, 0, 8) });
        // 項目は 1 枚のカードにまとめ、細い線で区切る (1 項目 1 枚の箱が並ぶと、箱の縁ばかりが目に入る)
        var rows = new StackPanel { Classes = { "rows" } };
        var list = items.ToList();
        foreach (var item in list)
        {
            if (openGroup is not null && GroupOf(item) is { } group)
            {
                if (item.Property.Name == group.Properties.First(p => list.Any(i => i.Property.Name == p)))
                    rows.Children.Add(GroupCard(group, openGroup));
                continue;
            }
            rows.Children.Add(Card(item, SettingEditors.Create(new EditorContext(item, store, owner))));
            if (OperatingSystem.IsWindows()) rows.Children.AddRange(WindowsCards.After(item));
        }
        if (rows.Children.Count > 0) cards.Children.Add(new Border { Classes = { "cardGroup" }, Child = rows });
        return cards;
    }

    /// <summary>この分類の項目を既定値に戻す。変えたらすぐ保存するので、確かめてから戻す。</summary>
    private static Button ResetButton(string category, IReadOnlyList<SettingItem> items, SettingsStore store, Window owner)
    {
        var button = SettingEditors.Button("この分類を既定値に戻す…", async () =>
        {
            if (!await Dialogs.Ask(owner, "既定値に戻す", $"「{category}」の設定をすべて既定値に戻しますか？", ok: "戻す")) return;
            var defaults = new Settings();
            store.Replace(settings =>
            {
                var next = settings.Clone();
                foreach (var item in items) item.Property.SetValue(next, item.Property.GetValue(defaults));
                return next;
            });
        });
        button.Margin = new Thickness(0, 12, 0, 0);
        return button;
    }

    /// <summary>まとまりのカード。押すと、まとまりのページに移る。</summary>
    private static Button GroupCard(Group group, Action<string> open)
    {
        var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = group.Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = group.Description, Classes = { "hint" } });
        var chevron = new FluentAvalonia.UI.Controls.FASymbolIcon { Symbol = FluentAvalonia.UI.Controls.FASymbol.ChevronRight, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 24 };
        Grid.SetColumn(chevron, 1);
        grid.Children.Add(text);
        grid.Children.Add(chevron);
        var button = new Button { Classes = { "cardButton" }, Content = grid };
        AutomationProperties.SetName(button, group.Title);
        button.Click += (_, _) => open(group.Title);
        return button;
    }

    /// <summary>
    /// まとまりのページ。上に「分類 › まとまり」を出し、分類の名前を押すと back で分類のページに戻る。
    /// items はすべての項目 (この中からまとまりの項目を選ぶ)。
    /// </summary>
    public static Control GroupPage(string title, string category, IEnumerable<SettingItem> items, SettingsStore store, Window owner, Action back)
    {
        var group = Groups.Single(g => g.Title == title);
        var parent = new Button { Content = category, Classes = { "breadcrumb" } };
        parent.Click += (_, _) => back();
        var path = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(0, 0, 0, 10),
            Children =
            {
                MainWindow.Tile(category, 38)!,
                parent,
                new FluentAvalonia.UI.Controls.FASymbolIcon { Symbol = FluentAvalonia.UI.Controls.FASymbol.ChevronRight, FontSize = 14, VerticalAlignment = VerticalAlignment.Center },
                Pages.Header(title),
            },
        };
        path.Children[^1].Margin = default;
        var page = new StackPanel { Spacing = 4, Classes = { "page" } };
        page.Children.Add(path);
        var hint = Pages.Hint(group.Description);
        hint.Margin = new Thickness(0, 0, 0, 8);
        page.Children.Add(hint);
        page.Children.Add(Cards(items.Where(i => group.Properties.Contains(i.Property.Name)), store, owner, openGroup: null));
        return page;
    }

    private static Border Card(SettingItem item, Editor editor)
    {
        var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = item.Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (item.Description.Length > 0)
            text.Children.Add(new SelectableTextBlock { Text = item.Description, Classes = { "hint" } });
        // スイッチ・プルダウンには見出しの文字が無いので、読み上げには項目名で読ませる
        AutomationProperties.SetName(editor.Control, item.Title);
        var grid = new Grid { ColumnSpacing = 24, RowSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        grid.Children.Add(text);
        if (editor.Wide)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(editor.Control, 1);
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            Grid.SetColumn(editor.Control, 1);
            editor.Control.VerticalAlignment = VerticalAlignment.Center;
        }
        grid.Children.Add(editor.Control);
        return new Border { Classes = { "card" }, Child = grid };
    }

    private static Group? GroupOf(SettingItem item) => Groups.FirstOrDefault(g => g.Properties.Contains(item.Property.Name));

    /// <summary>words をすべて (大文字小文字を区別せず) 名前・説明・設定のキー・まとまりの名前 (「コードのコメント」など) に含む項目。</summary>
    public static bool Matches(SettingItem item, string[] words) =>
        words.All(word => item.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
            item.Description.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
            item.Property.Name.Contains(word, StringComparison.OrdinalIgnoreCase) ||
            GroupOf(item)?.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase) == true);
}
