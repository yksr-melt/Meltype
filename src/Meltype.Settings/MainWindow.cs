// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FluentAvalonia.UI.Controls;
using Meltype.Config;
using Meltype.Dictionary;

namespace Meltype.SettingsApp;

/// <summary>左に検索とページの一覧、右に選んだページと、その下に入力プレビュー。ページは設定の分類と、設定以外の操作 (<see cref="Pages"/>)。</summary>
internal sealed class MainWindow : Window
{
    /// <summary>
    /// 左の一覧の順とアイコン。設定の分類 (Settings の Category) と設定以外のページ (<see cref="Pages"/>) を並べる。
    /// 分類と同じ名前のページは、ページの上に分類の設定を並べる (設定と、それが使うデータを 1 か所で見せる)。
    /// アイコンは、見出しの文字だけより、どのページかを目で探しやすくするため。地の色は水色とピンクを交互にする (<see cref="Tile"/>)。
    /// </summary>
    private static readonly (string Title, FASymbol Icon)[] PageOrder =
    [
        (AboutPage.Title, FASymbol.Home),
        ("入力方式", FASymbol.Edit),
        ("英語 / 日本語の判定", FASymbol.Globe),
        ("変換", FASymbol.Switch),
        ("便利変換", FASymbol.StarEmphasis),
        ("記号・スペース", FASymbol.Font),
        ("キー操作", FASymbol.Keyboard),
        ("表示", FASymbol.View),
        ("動作する場面", FASymbol.ViewAll),
        (UserDictionaryPage.Title, FASymbol.Library),
        (SnippetsPage.Title, FASymbol.Comment),
        (LearningPage.Title, FASymbol.Bookmark),
        (KeyCountPage.Title, FASymbol.Clock),
        ("更新", FASymbol.Sync),
        ("バックアップ", FASymbol.Save),
        // プロファイルは使う人が少ないので、一覧の下に置く
        ("プロファイル", FASymbol.Contact),
    ];

    /// <summary>ページのアイコンを、ページの色の角の丸い地に載せる (左の一覧と、ページの見出し)。一覧に無いページなら null。</summary>
    internal static Border? Tile(string title, double size)
    {
        var index = Array.FindIndex(PageOrder, p => p.Title == title);
        if (index < 0) return null;
        var (_, icon) = PageOrder[index];
        var tone = index % 2 == 0 ? "Sky" : "Pink";
        var glyph = new FASymbolIcon { Symbol = icon, FontSize = size * 0.58, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var tile = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.3), VerticalAlignment = VerticalAlignment.Center, Child = glyph };
        // 色はライト / ダークで変わるので、リソースの名前で引く
        tile.Bind(Border.BackgroundProperty, tile.GetResourceObservable($"MeltTile{tone}"));
        glyph.Bind(FASymbolIcon.ForegroundProperty, glyph.GetResourceObservable($"MeltTile{tone}Ink"));
        return tile;
    }

    private readonly SettingsStore _store = new();
    private readonly IReadOnlyList<(string Category, IReadOnlyList<SettingItem> Items)> _catalog = [.. SettingsCatalog.ForThisPlatform().OrderBy(g => PageIndex(g.Category))];
    private readonly Page[] _pages;
    private readonly TextBox _search = new() { PlaceholderText = "設定を検索" };
    private readonly ListBox _navigation = new();
    private readonly ScrollViewer _content = new();

    public MainWindow(string[] args)
    {
        Title = "Meltype";
        // 大きさは指定せず Avalonia の既定に任せる。固定すると、拡大率が高い画面で作業領域に入らない (#3105)
        MinWidth = 640;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // 設定以外のページは、分類の設定を出していても作り直さない (ShowsSettings が false)。作り直すと、打ちかけの定型文などが消える
        Page[] others = [.. Pages.All(this, _store, () => (_view as View.Browsing)?.AddWord, title => SettingsPage.Cards(_catalog.FirstOrDefault(g => g.Category == title).Items ?? [], _store, this, OpenGroup)),
            new Page("プロファイル", () => ProfilesPage.Build(_store, this), ShowsSettings: true)];
        // 起動直後に有効・一時停止と終了を操作できるように、先頭の Meltype は動かさない。
        var pinned = (_store.Current.PinnedSettingsPages ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        int Priority(string title) => title == AboutPage.Title ? -1 : Array.IndexOf(pinned, title) is >= 0 and var index ? index : int.MaxValue;
        _pages = [.. _catalog.Where(g => others.All(p => p.Title != g.Category))
            .Select(g => new Page(g.Category, () => SettingsPage.Build([g], _store, this, OpenGroup), ShowsSettings: true))
            .Concat(others)
            .OrderBy(p => Priority(p.Title)).ThenBy(p => PageIndex(p.Title))];
        _navigation.ItemsSource = _pages.Select(p => NavigationItem(p.Title)).ToList();
        // --add-word [語 [読み]]: ユーザー辞書のページを、登録欄に語と読みを入れて開く (Windows の単語の登録のホットキー)
        _view = args is ["--add-word", .. var word]
            ? new View.Browsing(_pages.Single(p => p.Title == UserDictionaryPage.Title), new UserWord(word.ElementAtOrDefault(1) ?? "", word.ElementAtOrDefault(0) ?? ""))
            : new View.Browsing(_pages[0]);
        Show(keepOffset: false);
        // --release-notes: 更新したあとの初めての起動で、Meltype.exe (Windows) と入力している Meltype (Mac・IBus・fcitx5) がリリースノートを出させる
        if (args is ["--release-notes"]) Opened += async (_, _) => await ReleaseNotesWindow.Show(this, _store, updated: true);
        // --welcome: 初めて起動したときに、Meltype.exe (Windows) と入力している Meltype (Mac・IBus・fcitx5) が使い方を出させる
        if (args is ["--welcome"]) Opened += async (_, _) => await WelcomeWindow.Show(this);
        _navigation.SelectionChanged += (_, _) =>
        {
            // 検索を始めて一覧の選択を外したときは -1
            if (_navigation.SelectedIndex < 0) return;
            var page = _pages[_navigation.SelectedIndex];
            // まとまりのページでは、一覧はその分類を選んだままにする (Show が選び直しても、分類のページに戻さない)
            if (_view is View.Browsing { Page: var current } && current == page || _view is View.Group { Back: var back } && back == page) return;
            Go(new View.Browsing(page));
        };
        _search.TextChanged += (_, _) =>
        {
            var words = (_search.Text ?? "").Split(' ', '　', StringSplitOptions.RemoveEmptyEntries);
            switch (_view, words.Length)
            {
                case (View.Browsing browsing, > 0): Go(new View.Searching(words, browsing.Page)); break;
                case (View.Group group, > 0): Go(new View.Searching(words, group.Back)); break;
                case (View.Searching searching, > 0): Go(searching with { Words = words }); break;
                case (View.Searching searching, 0): Go(new View.Browsing(searching.Back)); break;
            }
        };
        // ほかのプロセスが config.json を書いたら、出している値を読み直す
        // 設定を出していないページ (ユーザー辞書・定型文など) は、打ちかけの入力を消さないように作り直さない
        _store.Changed += () =>
        {
            if (_view is View.Searching or View.Group or View.Browsing { Page.ShowsSettings: true }) Show(keepOffset: true);
        };
        _store.Failed += message => _ = Dialogs.Inform(this, "設定を保存できませんでした", $"{AppPaths.ConfigFile}\n\n{message}");

        var sidebar = new DockPanel { Width = 240, Margin = new Thickness(10, 12, 10, 8) };
        _search.Margin = new Thickness(0, 0, 0, 10);
        sidebar.Children.Add(Dock(Brand(), Avalonia.Controls.Dock.Top));
        sidebar.Children.Add(Dock(_search, Avalonia.Controls.Dock.Top));
        sidebar.Children.Add(_navigation);
        var root = new DockPanel();
        root.Children.Add(Dock(new Border { Classes = { "sidebar" }, Child = sidebar }, Avalonia.Controls.Dock.Left));
        // Tab で、ページの項目からプレビューの順に移る (DockPanel の Bottom にすると、プレビューが先になる)
        var right = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        right.Children.Add(_content);
        var preview = Preview();
        Grid.SetRow(preview, 1);
        right.Children.Add(preview);
        root.Children.Add(right);
        Content = root;
    }

    /// <summary>右に出しているもの。一覧の選択と検索欄の文字は、この値から決める。</summary>
    private View _view;

    private abstract record View
    {
        private View() { }

        /// <summary>一覧で選んだページ。AddWord は起動の引数でユーザー辞書の登録欄に入れる語 (ほかのページに移ったら捨てる)。</summary>
        public sealed record Browsing(Page Page, UserWord? AddWord = null) : View;

        /// <summary>すべての分類から Words に一致する設定。検索欄を空にしたら Back のページに戻る。</summary>
        public sealed record Searching(string[] Words, Page Back) : View;

        /// <summary>分類のページ Back の中の、細かい項目のまとまり (<see cref="SettingsPage.GroupPage"/>)。</summary>
        public sealed record Group(string Title, Page Back) : View;
    }

    /// <summary>まとまりのカードを押したら、今の分類のページの下の階層としてまとまりのページに移る。</summary>
    private void OpenGroup(string title)
    {
        if (_view is View.Browsing browsing) Go(new View.Group(title, browsing.Page));
    }

    private void Go(View next)
    {
        _view = next;
        Show(keepOffset: false);
    }

    /// <summary>
    /// 入力プレビュー: 変えた設定を、入力している Meltype でそのまま試す欄。ページの外に置くので、ページを移っても打った文章が残る。
    /// 設定アプリの中で入力の本体 (ImeHost) を動かさない: OS の IME とキーを取り合い、候補の表示も本物と別に描くことになる。
    /// </summary>
    private static Border Preview()
    {
        var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 72, PlaceholderText = "Meltype でここに打つと、今の設定を試せます (変えた設定は 1 秒ほどで反映します)" };
        AutomationProperties.SetName(text, "入力プレビュー");
        var header = new DockPanel();
        // 入力欄にフォーカスを戻さない: 戻すと、fcitx5 では変換中の文字が、消した後の入力欄に確定する
        var clear = SettingEditors.Button("入力をクリア", text.Clear);
        header.Children.Add(Dock(clear, Avalonia.Controls.Dock.Right));
        var heading = Pages.Heading("入力プレビュー");
        heading.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(heading);
        return new Border { Classes = { "preview" }, Child = new StackPanel { Spacing = 8, Children = { header, text } } };
    }

    /// <summary>左の一覧の上の、ロゴと名前。</summary>
    private static StackPanel Brand()
    {
        var logo = new Image { Source = new Bitmap(AssetLoader.Open(new Uri("avares://MeltypeSettings/Assets/icon.png"))), Width = 28, Height = 28 };
        var name = new TextBlock { Text = "Meltype", FontSize = 18, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(8, 2, 0, 12),
            Children = { logo, name },
        };
    }

    private static StackPanel NavigationItem(string title)
    {
        var item = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children =
            {
                Tile(title, 26)!,
                new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        AutomationProperties.SetName(item, title);
        return item;
    }

    private static int PageIndex(string title) => Array.FindIndex(PageOrder, p => p.Title == title) is >= 0 and var index ? index
        : throw new InvalidOperationException($"左の一覧のどこに並べるかを決めていないページ: 「{title}」 (MainWindow.PageOrder に足す)");

    private static Control Dock(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    /// <summary>
    /// _view を右に出し、一覧の選択と検索欄を _view に合わせる。keepOffset は同じものを作り直すとき、見ていた位置のままにする。
    /// 一覧の選択と検索欄を書き換えると SelectionChanged・TextChanged が呼ばれるが、どちらも _view と同じ状態なので Go しない。
    /// </summary>
    private void Show(bool keepOffset)
    {
        var offset = _content.Offset;
        switch (_view)
        {
            case View.Browsing browsing:
                // 検索中にページを選んだら、検索の文字を消す
                _search.Text = "";
                _navigation.SelectedIndex = Array.IndexOf(_pages, browsing.Page);
                _content.Content = browsing.Page.Build();
                break;
            case View.Group group:
                _search.Text = "";
                _navigation.SelectedIndex = Array.IndexOf(_pages, group.Back);
                _content.Content = SettingsPage.GroupPage(group.Title, group.Back.Title, _catalog.SelectMany(g => g.Items), _store, this, () => Go(new View.Browsing(group.Back)));
                break;
            case View.Searching searching:
                // 選択を外す: 外さないと、検索の前に開いていたページを選び直せない (選択が変わらない)
                _navigation.SelectedIndex = -1;
                var found = _catalog.Select(g => (g.Category, (IReadOnlyList<SettingItem>)g.Items.Where(i => SettingsPage.Matches(i, searching.Words)).ToList()))
                    .Where(g => g.Item2.Count > 0).ToList();
                _content.Content = found.Count > 0
                    ? SettingsPage.Build(found, _store, this, openGroup: null)
                    : new TextBlock { Text = "一致する設定がありません。", Margin = new Thickness(32, 24), Opacity = 0.7 };
                break;
            default:
                throw new System.Diagnostics.UnreachableException();
        }
        _content.Offset = keepOffset ? offset : default;
    }
}

/// <summary>左の一覧の 1 項目。選ぶたびに Build で作り直す (状態を持たない)。ShowsSettings は config.json の値を出すページ (書き換わったら作り直す)。</summary>
internal sealed record Page(string Title, Func<Control> Build, bool ShowsSettings = false);
