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
/// 細かい項目のまとまり (<see cref="Groups"/>) は、ページには 1 枚のカードだけを置き、押すと別の窓に並べる。
/// </summary>
internal static class SettingsPage
{
    /// <summary>別の窓にまとめる項目。Width は窓の幅 (表を出すものは広くする)。</summary>
    private sealed record Group(string Title, string Description, string[] Properties, double Width = 640);

    /// <summary>
    /// ページを短くするために、別の窓にまとめる項目。同じことの細かい設定・使う人の少ない設定をまとめる。
    /// カードはまとまりの最初の項目の位置に置く。検索の結果には、まとめずにそのまま出す (どこにあるかを探させない)。
    /// </summary>
    private static readonly Group[] Groups =
    [
        new("コードのコメント", "種類「コード」のアプリで、日本語を判定するコメントの記号です。",
            [nameof(Settings.CodeCommentSlash), nameof(Settings.CodeCommentBlock), nameof(Settings.CodeCommentHash), nameof(Settings.CodeCommentDash), nameof(Settings.CodeCommentHtml), nameof(Settings.CodeCommentRem)]),
        new("Zenzai の詳しい設定", "llama-server・モデル・GPU。ふつうは空のままで使えます。",
            [nameof(Settings.ZenzaiServerPath), nameof(Settings.ZenzaiModelPath), nameof(Settings.ZenzaiDevice)]),
        new("文節の操作", "文節に分けて変換しているときのキーの動きです。",
            [nameof(Settings.EscRevertsSelectedClause), nameof(Settings.FunctionKeysAffectSelectedClause), nameof(Settings.AtokConversionKeys), nameof(Settings.PartialCommit), nameof(Settings.ConversionStartsAtLastClause)]),
        new("Control キーの割り当て", "入力中の Ctrl + 英字で使うキーです。",
            [nameof(Settings.ControlKeys), nameof(Settings.ControlKeyBindings)], 720),
        new("入力モードの表示の色", "「あ」「A」の色を変えます。",
            [nameof(Settings.ModeIndicatorJapaneseColor), nameof(Settings.ModeIndicatorDirectColor), nameof(Settings.ModeIndicatorTextColor)]),
        new("変換ボックスのカスタムの色", "「変換ボックスの色」をカスタムにしたときの色です。",
            [nameof(Settings.CompositionCustomBackColor), nameof(Settings.CompositionCustomTextColor)]),
        new("アプリ別設定", "アプリごとに ON/OFF と種類 (一般・コード・ゲーム) を決めます。",
            [nameof(Settings.AppRules), nameof(Settings.AppKinds)], 820),
    ];

    /// <param name="search">検索の結果 (いくつもの分類の一部)。分類ごとの「既定値に戻す」を出さない。</param>
    public static Control Build(IEnumerable<(string Category, IReadOnlyList<SettingItem> Items)> groups, SettingsStore store, Window owner, bool search)
    {
        var page = new StackPanel { Spacing = 4, Classes = { "page" } };
        var first = true;
        foreach (var (category, items) in groups)
        {
            var header = Pages.Header(category);
            // 検索の結果の 2 つ目からの分類は、前の分類と間を空ける
            if (!first) header.Margin = new Thickness(0, 24, 0, 8);
            page.Children.Add(header);
            page.Children.Add(Cards(items, store, owner, profileNote: first, grouped: !search));
            first = false;
            if (!search) page.Children.Add(ResetButton(category, items, store, owner));
        }
        return page;
    }

    /// <summary>項目のカードを縦に並べる。設定以外のページ (<see cref="Pages"/>) の上にも置く。grouped なら <see cref="Groups"/> の項目を 1 枚にまとめる。</summary>
    public static StackPanel Cards(IEnumerable<SettingItem> items, SettingsStore store, Window owner, bool profileNote = true, bool grouped = true)
    {
        var cards = new StackPanel { Spacing = 4 };
        // 値はトレイで選んだプロファイルにも入るので、プロファイルを使い分けている人には、どれを変えているかを出す
        if (profileNote && store.Current.Profiles.Count > 1)
            cards.Children.Add(new TextBlock { Text = $"プロファイル「{store.Current.ActiveProfile}」の値を変えています。", Classes = { "hint" }, Margin = new Thickness(0, 0, 0, 8) });
        var list = items.ToList();
        foreach (var item in list)
        {
            if (grouped && GroupOf(item) is { } group)
            {
                if (item.Property.Name == group.Properties.First(p => list.Any(i => i.Property.Name == p)))
                    cards.Children.Add(GroupCard(group, [.. list.Where(i => group.Properties.Contains(i.Property.Name))], store, owner));
                continue;
            }
            cards.Children.Add(Card(item, SettingEditors.Create(new EditorContext(item, store, owner))));
            if (OperatingSystem.IsWindows()) cards.Children.AddRange(WindowsCards.After(item));
        }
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

    /// <summary>まとまりのカード。押すと、まとめた項目を別の窓に並べる。窓を開いている間にほかのプロセスが書いたら、窓の中を作り直す。</summary>
    private static Button GroupCard(Group group, IReadOnlyList<SettingItem> items, SettingsStore store, Window owner)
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
        button.Click += async (_, _) => await Pages.Popup(owner, group.Title, group.Width, window =>
        {
            var content = new StackPanel { Spacing = 12, Classes = { "page" } };
            void Show()
            {
                content.Children.Clear();
                content.Children.Add(Pages.Header(group.Title));
                content.Children.Add(Pages.Hint(group.Description));
                content.Children.Add(Cards(items, store, window, profileNote: false, grouped: false));
            }
            Show();
            store.Changed += Show;
            window.Closed += (_, _) => store.Changed -= Show;
            return content;
        });
        return button;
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
