// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Automation;
using Meltype.Config;

namespace Meltype.SettingsApp;

/// <summary>
/// 設定の項目を、分類ごとに 1 枚のカードに行で並べる (<see cref="Pages.Section"/>・<see cref="Pages.Item"/>)。
/// 細かい項目のまとまり (<see cref="Groups"/>) は、カードに押せる行を 1 つだけ置き、押すとまとまりのページ (<see cref="GroupPage"/>) に移る。
/// </summary>
internal static class SettingsPage
{
    private sealed record Group(string Title, string Description, string[] Properties);

    /// <summary>
    /// ページを短くするために、まとまりのページに分ける項目。同じことの細かい設定・使う人の少ない設定をまとめる。
    /// まとまりの行は、まとまりの最初の項目の位置に置く。検索の結果には、まとめずにそのまま出す (どこにあるかを探させない)。
    /// </summary>
    private static readonly Group[] Groups =
    [
        new("コードのコメント", "種類「コード」のアプリで、日本語を判定するコメントの記号です。",
            [nameof(Settings.CodeCommentSlash), nameof(Settings.CodeCommentBlock), nameof(Settings.CodeCommentHash), nameof(Settings.CodeCommentDash), nameof(Settings.CodeCommentHtml), nameof(Settings.CodeCommentRem)]),
        new("Zenzai の詳しい設定", "llama-server・モデル。通常は空のままで使えます。",
            [nameof(Settings.ZenzaiServerPath), nameof(Settings.ZenzaiModelPath)]),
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

    /// <param name="openGroup">まとまりの行を押したときに、その名前で呼ぶ。null なら検索の結果 (いくつもの分類の一部) で、まとめずに並べ、分類ごとの「既定値に戻す」も出さない。</param>
    public static Control Build(IEnumerable<(string Category, IReadOnlyList<SettingItem> Items)> groups, SettingsStore store, Window owner, Action<string>? openGroup)
    {
        var search = openGroup is null;
        var page = new StackPanel { Classes = { "page" } };
        var first = true;
        foreach (var (category, items) in groups)
        {
            // 検索の結果では、分類はページの見出しでなく、結果の見出し (MainWindow) の下の小見出しにする (通常のページと見分けられるように)
            page.Children.Add(search ? SectionHeader(category) : Pages.Header(category));
            page.Children.Add(Cards(items, store, owner, openGroup, profileNote: first));
            first = false;
            if (!search) page.Children.Add(ResetButton(category, items, store, owner));
        }
        return page;
    }

    public static TextBlock SectionHeader(string text)
    {
        var header = new TextBlock { Text = text, Classes = { "sectionHeader" } };
        AutomationProperties.SetHeadingLevel(header, 2);
        return header;
    }

    /// <summary>項目の行を 1 枚のカードに並べる。設定以外のページ (<see cref="Pages"/>) の上にも置く。openGroup があれば <see cref="Groups"/> の項目を 1 行にまとめる。</summary>
    public static StackPanel Cards(IEnumerable<SettingItem> items, SettingsStore store, Window owner, Action<string>? openGroup, bool profileNote = true)
    {
        var cards = new StackPanel { Spacing = 8 };
        // 値はトレイで選んだプロファイルにも入るので、プロファイルを使い分けている人には、どれを変えているかを出す
        if (profileNote && store.Current.Profiles.Count > 1)
            cards.Children.Add(Pages.Hint($"プロファイル「{store.Current.ActiveProfile}」の値を変えています。"));
        var rows = new List<Control>();
        var list = items.ToList();
        foreach (var item in list)
        {
            if (openGroup is not null && GroupOf(item) is { } group)
            {
                if (item.Property.Name == group.Properties.First(p => list.Any(i => i.Property.Name == p)))
                    rows.Add(Pages.LinkItem(group.Title, group.Description, () => openGroup(group.Title)));
                continue;
            }
            rows.Add(Card(item, SettingEditors.Create(new EditorContext(item, store, owner))));
            if (OperatingSystem.IsWindows()) rows.AddRange(WindowsCards.After(item));
        }
        if (rows.Count > 0) cards.Children.Add(Pages.Section(rows));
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
        button.Margin = new Thickness(0, 4, 0, 0);
        return button;
    }

    /// <summary>
    /// まとまりのページ。上に「← 分類」を出し、押すと back で分類のページに戻る (見出しと同じ大きさにすると、戻るボタンと分からない)。
    /// items はすべての項目 (この中からまとまりの項目を選ぶ)。
    /// </summary>
    public static Control GroupPage(string title, string category, IEnumerable<SettingItem> items, SettingsStore store, Window owner, Action back)
    {
        var group = Groups.Single(g => g.Title == title);
        var parent = new Button
        {
            Classes = { "back" },
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    new FluentAvalonia.UI.Controls.FASymbolIcon { Symbol = FluentAvalonia.UI.Controls.FASymbol.Back, FontSize = 14, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = category, VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        AutomationProperties.SetName(parent, $"{category} に戻る");
        parent.Click += (_, _) => back();
        var page = new StackPanel { Classes = { "page" } };
        page.Children.Add(parent);
        page.Children.Add(Pages.Header(title));
        page.Children.Add(Pages.Hint(group.Description));
        page.Children.Add(Cards(items.Where(i => group.Properties.Contains(i.Property.Name)), store, owner, openGroup: null));
        return page;
    }

    private static Border Card(SettingItem item, Editor editor)
    {
        // 説明は選んでコピーできるようにする (パス・例文など)。キーボードでもコピーできるように、Tab で止める
        SelectableTextBlock? description = null;
        if (item.Description.Length > 0)
        {
            description = new SelectableTextBlock { Text = item.Description, Classes = { "hint" } };
            AutomationProperties.SetHelpText(editor.Control, item.Description);
        }
        return Pages.Item(item.Title, description, editor.Control, editor.Wide);
    }

    private static Group? GroupOf(SettingItem item) => Groups.FirstOrDefault(g => g.Properties.Contains(item.Property.Name));

    /// <summary>words をすべて (大文字小文字を区別せず) 名前・説明・設定のキー・まとまりの名前 (「コードのコメント」など)・分類の名前 (「表示 色」と絞り込めるように) に含む項目。</summary>
    public static bool Matches(SettingItem item, string category, string[] words) =>
        words.All(word => item.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
            category.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
            item.Description.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
            item.Property.Name.Contains(word, StringComparison.OrdinalIgnoreCase) ||
            GroupOf(item)?.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase) == true);
}
