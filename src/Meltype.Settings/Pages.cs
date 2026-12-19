// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using FluentAvalonia.UI.Controls;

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
        var page = new StackPanel { Classes = { "page" } };
        page.Children.Add(Header(title));
        if (description.Length > 0) page.Children.Add(Hint(description));
        foreach (var part in parts) page.Children.Add(part);
        return page;
    }

    /// <summary>ページの見出し。左の一覧にあるページなら、左にそのページのアイコンを置く。</summary>
    public static Control Header(string title)
    {
        var text = new TextBlock { Text = title, Classes = { "pageHeader" }, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetHeadingLevel(text, 1);
        if (MainWindow.Tile(title, large: true) is not { } tile) return text;
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 0, 0, 4), Children = { tile, text } };
    }

    /// <summary>
    /// 行 (<see cref="Item"/>・押せる行) を区切りの線で縦に並べる 1 枚のカード。設定の分類に 1 枚にする。
    /// 線は 2 行目からの上の線にする (カードの線と重ならないように)。
    /// </summary>
    public static Border Section(IEnumerable<Control> rows)
    {
        var stack = new StackPanel();
        foreach (var row in rows)
        {
            if (stack.Children.Count > 0)
            {
                if (row is Border border) border.BorderThickness = new Thickness(0, 1, 0, 0);
                else if (row is TemplatedControl templated) templated.BorderThickness = new Thickness(0, 1, 0, 0);
            }
            stack.Children.Add(row);
        }
        return new Border { Classes = { "section" }, Child = new Border { Classes = { "sectionBody" }, Child = stack } };
    }

    /// <summary>
    /// カードの中の 1 行: 名前と説明 (detail) が左、部品 (control) が右。wide なら部品を名前の下に幅いっぱいで出す (表など)。
    /// 狭い窓では右の部品の分だけ名前が細切れに折り返すので、行の幅が <see cref="StackBelow"/> より狭いと、スイッチ以外の部品を名前の下に回す。
    /// </summary>
    public static Border Item(string title, Control? detail, Control control, bool wide = false)
    {
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, Classes = { "itemTitle" } });
        if (detail is not null) text.Children.Add(detail);
        // スイッチ・プルダウンには見出しの文字が無いので、読み上げには項目名で読ませる
        if (string.IsNullOrEmpty(AutomationProperties.GetName(control))) AutomationProperties.SetName(control, title);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 16 };
        grid.Children.Add(text);
        grid.Children.Add(control);
        var row = new Border { Classes = { "row" }, Child = grid };
        if (wide)
        {
            Place(below: true);
            return row;
        }
        Place(below: false);
        if (control is not ToggleSwitch) row.SizeChanged += (_, e) => Place(e.NewSize.Width < StackBelow);
        return row;

        void Place(bool below)
        {
            // 2 行目が空のときに間を取ると、説明の無い行が高くなる
            grid.RowSpacing = below ? 8 : 0;
            Grid.SetColumnSpan(text, below ? 2 : 1);
            Grid.SetRow(control, below ? 1 : 0);
            Grid.SetColumn(control, below ? 0 : 1);
            Grid.SetColumnSpan(control, below ? 2 : 1);
            control.HorizontalAlignment = below && !wide ? HorizontalAlignment.Left : wide ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
            control.VerticalAlignment = VerticalAlignment.Center;
        }
    }

    /// <summary>
    /// 行の幅がこれより狭いと、部品を名前の下に回す。プルダウン・入力欄の最小幅 200 の横に、名前が 1 行に 10 文字ほど入る幅
    /// (行の左右の余白 32・列の間 16 を含む)。
    /// </summary>
    private const double StackBelow = 480;

    /// <summary>押すと別のページを開く行。右に「›」を出し、乗せると地の色が変わる (通常の行は変わらない)。</summary>
    public static Button LinkItem(string title, string description, Action open)
    {
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, Classes = { "itemTitle" } });
        if (description.Length > 0) text.Children.Add(Hint(description));
        var chevron = new FASymbolIcon { Symbol = FASymbol.ChevronRight, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
        Grid.SetColumn(chevron, 1);
        grid.Children.Add(text);
        grid.Children.Add(chevron);
        var button = new Button { Classes = { "rowButton" }, Content = grid };
        AutomationProperties.SetName(button, title);
        AutomationProperties.SetHelpText(button, description);
        button.Click += (_, _) => open();
        return button;
    }

    /// <summary>キーの名前 1 つを、キーキャップの形で出す。</summary>
    public static Border Keycap(string key) => new() { Classes = { "keycap" }, Child = new TextBlock { Text = key } };

    /// <summary>「Ctrl + Alt + F12」のようなキー操作を、キーキャップを + でつないで出す。読み上げには元の文字を読ませる。</summary>
    public static Control Keys(string description)
    {
        var row = new WrapPanel { ItemSpacing = 4, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (key, index) in description.Split(" + ").Select((k, i) => (k, i)))
        {
            if (index > 0) row.Children.Add(new TextBlock { Text = "+", Classes = { "hint" }, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(Keycap(key));
        }
        AutomationProperties.SetName(row, description);
        return row;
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

    /// <summary>独立したまとまり (登録の欄・図など) のカード。設定の行は <see cref="Section"/> に並べる。</summary>
    public static Border Card(params Control[] children)
    {
        var stack = new StackPanel { Spacing = 8 };
        foreach (var child in children) stack.Children.Add(child);
        return new Border { Classes = { "card" }, Child = stack };
    }

    public static TextBlock Hint(string text) => new() { Text = text, Classes = { "hint" } };

    public static TextBlock Heading(string text) => new() { Text = text, Classes = { "itemTitle" } };

    /// <summary>エラー・結果の 1 行 (空なら隠す)。出したら読み上げにも知らせる。</summary>
    public static TextBlock Message()
    {
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        return message;
    }

    public static void Show(TextBlock message, string text, bool error = false)
    {
        message.Text = text;
        message.Classes.Set("error", error);
        message.IsVisible = text.Length > 0;
    }

    /// <summary>ボタンなどを横に並べる。窓が狭ければ折り返す (右端のボタンが窓の外に切れないように)。</summary>
    public static WrapPanel Row(params Control[] children)
    {
        var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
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
