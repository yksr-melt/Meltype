// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Meltype.SettingsApp;

/// <summary>
/// 設定以外のページ (並びは MainWindow.PageOrder)。
/// どのページも、開くたび・操作するたびにデータフォルダーのファイルを Meltype.Core で読み直す (入力している Meltype も同じファイルを書くので、覚えておかない)。
/// </summary>
internal static class Pages
{
    /// <param name="newWord">ユーザー辞書の登録欄に入れておく語 (MainWindow の --add-word)。</param>
    /// <param name="settings">ページと同じ名前の分類の設定のカード。ページの上に並べる。</param>
    public static IEnumerable<Page> All(Window owner, SettingsStore store, Func<Dictionary.UserWord?> newWord, Func<string, Control> settings) =>
    [
        new(UserDictionaryPage.Title, () => UserDictionaryPage.Build(owner, newWord())),
        new(SnippetsPage.Title, () => SnippetsPage.Build(owner, store, settings(SnippetsPage.Title))),
        new(LearningPage.Title, () => LearningPage.Build(owner, settings(LearningPage.Title))),
        new(KeyCountPage.Title, () => KeyCountPage.Build(owner, settings(KeyCountPage.Title)), ShowsSettings: true),
        new("バックアップ", () => BackupPage.Build(owner)),
        // 有効 / 一時停止と動作モードは、トレイ・ホットキーでも変わるので、config.json が書き換わったら作り直す
        new(AboutPage.Title, () => AboutPage.Build(owner, store, settings(AboutPage.Title)), ShowsSettings: true),
    ];

    /// <summary>ページの見出しと説明を上に置き、続けて parts を縦に並べる。</summary>
    public static StackPanel Layout(string title, string description, params Control[] parts)
    {
        var page = new StackPanel { Spacing = 12, Classes = { "page" } };
        page.Children.Add(Header(title));
        if (description.Length > 0) page.Children.Add(Hint(description));
        foreach (var part in parts) page.Children.Add(part);
        return page;
    }

    /// <summary>ページの見出し。左の一覧にあるページなら、左にそのページのアイコンを置く。</summary>
    public static Control Header(string title)
    {
        var text = new TextBlock { Text = title, Classes = { "pageHeader" } };
        if (MainWindow.Tile(title, 38) is not { } tile) return text;
        text.Margin = default;
        text.VerticalAlignment = VerticalAlignment.Center;
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Margin = new Thickness(0, 0, 0, 10), Children = { tile, text } };
    }

    /// <summary>
    /// 別の窓を開いて content を出す (閉じるまで待つ)。ライセンスの全文など、読むだけでページに並べると長くなるもの。
    /// fixedBottom は、スクロールする content の下に固定して置く (使い方の試し打ちの欄)。close は閉じるボタンの文字。
    /// </summary>
    public static async Task Popup(Window owner, string title, double width, Control content, Control? fixedBottom = null, string close = "閉じる")
    {
        var window = new Window
        {
            Title = title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            // 項目が多くても画面からはみ出さないように、高さに上限を付けて中をスクロールする
            MaxHeight = Math.Max(400, (owner.Screens.ScreenFromWindow(owner)?.WorkingArea.Height ?? 900) / (owner.RenderScaling) - 80),
            MinWidth = 420,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var button = new Button { Content = close, IsCancel = true, IsDefault = true, Classes = { "accent" }, MinWidth = 96 };
        button.Click += (_, _) => window.Close();
        var footer = new Border { Classes = { "preview" }, Child = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { button } } };
        DockPanel.SetDock(footer, Dock.Bottom);
        var dock = new DockPanel { Children = { footer } };
        if (fixedBottom is not null)
        {
            DockPanel.SetDock(fixedBottom, Dock.Bottom);
            dock.Children.Add(fixedBottom);
        }
        dock.Children.Add(new ScrollViewer { Content = content });
        window.Content = dock;
        await window.ShowDialog(owner);
    }

    public static Border Card(params Control[] children)
    {
        var stack = new StackPanel { Spacing = 8 };
        foreach (var child in children) stack.Children.Add(child);
        return new Border { Classes = { "card" }, Child = stack };
    }

    /// <summary>左に見出しと message (と below)、右に control (ボタン・スイッチ) を置くカード (設定の項目のカードと同じ並び)。</summary>
    public static Border ActionCard(string title, Control control, TextBlock message, Control? below = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 24 };
        var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { Heading(title), message } };
        if (below is not null) text.Children.Add(below);
        AutomationProperties.SetName(control, title);
        Grid.SetColumn(control, 1);
        grid.Children.Add(text);
        grid.Children.Add(control);
        return new Border { Classes = { "card" }, Child = grid };
    }

    public static TextBlock Hint(string text) => new() { Text = text, Classes = { "hint" } };

    public static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold };

    /// <summary>エラー・結果の 1 行 (空なら隠す)。</summary>
    public static TextBlock Message() => new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };

    public static void Show(TextBlock message, string text, bool error = false)
    {
        message.Text = text;
        if (error) message.Foreground = Brushes.OrangeRed;
        else message.ClearValue(TextBlock.ForegroundProperty);
        message.IsVisible = text.Length > 0;
    }

    public static StackPanel Row(params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var child in children)
        {
            child.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(child);
        }
        return row;
    }

    /// <summary>ファイルを選んで中身を読む。選ばなければ null。</summary>
    public static async Task<byte[]?> OpenFile(Window owner, string title, string type, string[] patterns)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            FileTypeFilter = [new FilePickerFileType(type) { Patterns = patterns }, FilePickerFileTypes.All],
        });
        if (files.Count == 0) return null;
        await using var stream = await files[0].OpenReadAsync();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return memory.ToArray();
    }

    /// <summary>保存先を選んで content を書く。選ばなければ false。</summary>
    public static async Task<bool> SaveFile(Window owner, string title, string type, string pattern, string suggestedName, byte[] content)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            FileTypeChoices = [new FilePickerFileType(type) { Patterns = [pattern] }],
        });
        if (file is null) return false;
        await using var stream = await file.OpenWriteAsync();
        await stream.WriteAsync(content);
        return true;
    }
}
