// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using FluentAvalonia.UI.Controls;

namespace Meltype.SettingsApp;

/// <summary>
/// 設定アプリの見た目 (色・角・余白・文字の大きさ) の置き場所。ページの側では数値と色を書かず、ここのクラスと定数を使う。
/// 色には役割を持たせる: 水色は「押せる・変えられるもの」(スイッチ・ボタン・リンク・フォーカス)。左の一覧のアイコン・乗せた行・選んでいる行の色は、ロゴの 2 色 (水色・ピンク) を行ごとに交互にする。
/// 色はライト / ダークごとに <see cref="Colors"/> に置き、部品は名前 (Melt…) で引く (OS のテーマを切り替えたら変わる)。
/// 文字と操作の色は、置く地のどれに対しても WCAG 2.2 AA (文字 4.5:1・部品 3:1) を満たす値にする (docs/dev/VISUAL_DESIGN.md)。
/// </summary>
internal static class MeltypeTheme
{
    /// <summary>Meltype の色 (ロゴの水色を少し淡くしたもの)。FluentAvalonia のアクセントの元と、テーマで変えない図 (KeyCountPage・SetupWindow) に使う。</summary>
    public static readonly Color Brand = Color.Parse("#4FB9EE");

    /// <summary>ボタン・入力欄の角。カード (<see cref="CardRadius"/>) より小さくし、入れ物と押すものを形で分ける。</summary>
    public const double ControlRadius = 8;

    public const double CardRadius = 12;

    /// <summary>ページの左右の余白。</summary>
    public const double PageGutter = 24;

    /// <summary>カードの中の行の左右の余白。カードの外の見出し・説明の頭と、行の文字の頭をそろえる値ではない (カードの線の内側に余白を取る)。</summary>
    public const double RowGutter = 16;

    /// <summary>
    /// ライト / ダークの色。名前は役割で付け、色の名前 (水色・ピンクなど) を入れない。…Ink は、その面に載せる文字・アイコン。部品は平らな面にし、縁・影・グラデーションで立体に見せない。
    /// ダークの地は GNOME の設定 (libadwaita) のような明るめの灰色にし、一覧・カード・入力欄の順に面を明るくする。地・文字・線の明るさの差は絞る: 線を明るくし、文字を白に近づけると、OS のハイコントラストの画面に見える。部品は線より面の明るさで見せる。
    /// </summary>
    private static readonly (string Key, string Light, string Dark)[] Colors =
    [
        // ページの地。ライトは淡い水色 (雪)、左の一覧は淡い桜色で、ロゴの 2 色を画面の地に敷く。白いカードが浮いて見える濃さにする
        ("MeltBackground", "#F7FBFE", "#252429"),
        // 左の一覧と入力プレビューの地。淡い桜色で、Meltype の画面と分かるようにする
        ("MeltSidebar", "#FFEFF5", "#2F2B32"),
        ("MeltCard", "#FFFFFF", "#36353B"),
        // 押せる行 (まとまりのページを開く行) に乗せたとき・押したとき。押せるものは水色
        ("MeltRowHover", "#EAF4FC", "#3B434D"),
        ("MeltRowPressed", "#D8ECF8", "#3E4853"),
        // カードの線と、カードの中の行の区切り。ライトは淡いピンク。装飾の線なので 3:1 は要らない (押せる部品の境目は MeltControlLine が担う)
        ("MeltLine", "#FFD3E3", "#49434D"),
        ("MeltInk", "#3A3348", "#EDEAF1"),
        // 説明の文字。ライトはページの地で 5.7:1、左の一覧の地で 5.3:1
        ("MeltMuted", "#6B6079", "#B9B4C3"),
        // 押せる・変えられるものの濃い水色 (確定のボタン・リンク・フォーカス)。文字にも使うので、ライトは白の文字を載せて 5.9:1
        ("MeltAccent", "#09699C", "#7FC3E8"),
        ("MeltAccentInk", "#FFFFFF", "#112333"),
        ("MeltAccentHover", "#0B5E8B", "#93CFEF"),
        ("MeltAccentPressed", "#0A527A", "#6DB3DA"),
        // スイッチ・チェックの ON。文字を載せないので、ロゴの水色に近い明るさにする (白い地で 3.2:1。スイッチの行は乗せても地が変わらない)
        ("MeltSwitch", "#1897DB", "#6DB6DE"),
        ("MeltSwitchHover", "#0F86C4", "#80C2E6"),
        ("MeltSwitchPressed", "#1687C2", "#5FA7CF"),
        // 入力欄・プルダウン・OFF のスイッチの線。押せる部品の境目なので 3:1 を満たす (カードの線 MeltLine は装飾なので薄い)。
        // ライトは水色にする: 灰色は、淡い地の上で文字より先に目に入る
        ("MeltControlLine", "#4A90BD", "#81909F"),
        // 入力欄・プルダウンの地。FluentAvalonia の既定は半透明の白で、置く地によって色が変わる
        ("MeltField", "#FFFFFF", "#424148"),
        // ボタン: 線の無い水色の面。何のボタンかは文字で分かるので、地に 3:1 は要らない。ライトの文字は、乗せたときの地でも 5.3:1
        ("MeltButton", "#CBE7F9", "#3D5568"),
        ("MeltButtonHover", "#B9DEF6", "#466177"),
        ("MeltButtonInk", "#075985", "#CBE6F5"),
        // 左の一覧のアイコンと、行に乗せたとき・選んだときの色は、Primary (水色) と Secondary (ピンク) を行ごとに交互にする (MainWindow の NavigationItem)。…Hover は選んでいない行に乗せたときの地 (選んだときより淡くする)。…Selected は選んでいるページの地と文字で、文字は乗せたときの地でも 4.5:1 を満たす
        // …Icon は選んでいないページのアイコン。2 色の、地とのコントラストを揃える (横に名前の文字があるので、部品の 3:1 でよい)
        ("MeltNavPrimaryIcon", "#2380BC", "#99BED8"),
        ("MeltNavSecondaryIcon", "#C94F82", "#DDA9BD"),
        ("MeltNavPrimaryHover", "#E0F1FC", "#2D3A45"),
        ("MeltNavPrimarySelected", "#D0EAFA", "#2D4658"),
        ("MeltNavPrimarySelectedHover", "#C6E6F9", "#334C5F"),
        ("MeltNavPrimarySelectedInk", "#09699C", "#7FC3E8"),
        ("MeltNavSecondaryHover", "#FFE1EB", "#44333C"),
        ("MeltNavSecondarySelected", "#FFD9E7", "#533443"),
        ("MeltNavSecondarySelectedHover", "#FFCDE0", "#5E3C4D"),
        ("MeltNavSecondarySelectedInk", "#A52C60", "#F7B5CD"),
        // キーの名前のキーキャップの面と縁
        ("MeltKeyFace", "#FFFFFF", "#4A4853"),
        ("MeltKeyEdge", "#CFCBDA", "#625F6C"),
        ("MeltError", "#B1263C", "#FFA599"),
        // リリースノートと使い方の上の帯のグラデーション (HeadingBand)・節の見出しの地 (Primary 水色と Secondary ピンクを交互)・インラインコードと使い方のキーの地と、その上の文字 (見出し・強調・箇条書きの「・」)。
        // 文字は、帯の地・ページの地のどちらでも 4.5:1 を満たす (ライトは 5.1:1 以上)
        ("MeltNotesPrimarySoft", "#DDF1FC", "#2D4658"),
        ("MeltNotesSecondarySoft", "#FFDCE9", "#533443"),
        ("MeltNotesPrimaryInk", "#09699C", "#7FC3E8"),
        ("MeltNotesSecondaryInk", "#A52C60", "#F7B5CD"),
        // 図 (打鍵数) の 0 のマス・空の帯
        ("MeltEmpty", "#F1EEF4", "#45434B"),
        // 打鍵数の図の、左手・右手の割合の文字
        ("MeltLeftHandInk", "#09699C", "#7FC3E8"),
        ("MeltRightHandInk", "#A52C60", "#F7B5CD"),
        // ページの見出しのアイコンの台。横に名前の文字があるので、アイコンは部品の 3:1 でよい
        ("MeltHeaderTile", "#D6EEFC", "#37536A"),
        ("MeltHeaderTileInk", "#1679B8", "#A0D6F2"),
        // …TileSelected は、左の一覧で選んでいるページの塗りつぶした台
        ("MeltNavPrimaryTileSelected", "#1679B8", "#6DB6DE"),
        ("MeltNavPrimaryTileSelectedInk", "#FFFFFF", "#112333"),
        ("MeltNavSecondaryTileSelected", "#D2457A", "#E584A8"),
        ("MeltNavSecondaryTileSelectedInk", "#FFFFFF", "#3A1226"),
    ];

    /// <summary>
    /// FluentAvalonia の部品の色の上書き (テーマごと)。確定のボタンと入力欄のフォーカスの線を MeltAccent、スイッチとチェックを MeltSwitch、入力欄の線を MeltControlLine、ふつうのボタンを MeltButton にする。
    /// アクセントの色 (CustomAccentColor) だけで決めると、FluentAvalonia が明るさを変えた色を作り、ライトの白い地で 3:1 に届かない。
    /// </summary>
    private static IEnumerable<(string Key, string Melt)> FluentOverrides()
    {
        foreach (var (suffix, deep, @switch) in new[] { ("", "MeltAccent", "MeltSwitch"), ("PointerOver", "MeltAccentHover", "MeltSwitchHover"), ("Pressed", "MeltAccentPressed", "MeltSwitchPressed") })
        {
            yield return ("AccentButtonBackground" + suffix, deep);
            yield return ("AccentButtonForeground" + suffix, "MeltAccentInk");
            yield return ("ButtonBackground" + suffix, suffix == "" ? "MeltButton" : "MeltButtonHover");
            yield return ("ButtonForeground" + suffix, "MeltButtonInk");
            yield return ("ToggleSwitchStrokeOff" + suffix, "MeltControlLine");
            yield return ("ToggleSwitchKnobFillOff" + suffix, "MeltControlLine");
            yield return ("ToggleSwitchFillOn" + suffix, @switch);
            yield return ("ToggleSwitchStrokeOn" + suffix, @switch);
            yield return ("ToggleSwitchKnobFillOn" + suffix, "MeltAccentInk");
            yield return ("CheckBoxCheckBackgroundFillChecked" + suffix, @switch);
            yield return ("CheckBoxCheckBackgroundStrokeChecked" + suffix, @switch);
            // FluentAvalonia のチェックの記号は半透明の白で、押したときの水色の地では 3:1 に届かない
            yield return ("CheckBoxCheckGlyphForegroundChecked" + suffix, "MeltAccentInk");
        }
        // 開いたプルダウンで選んでいる項目の印。FluentAvalonia の既定 (アクセントから作る淡い水色) は、白い地で 3:1 に届かない
        yield return ("ComboBoxItemPillFillBrush", "MeltAccent");
        yield return ("TextControlBorderBrushFocused", "MeltAccent");
        foreach (var key in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "ComboBoxBorderBrush", "ComboBoxBorderBrushPointerOver" })
            yield return (key, "MeltControlLine");
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "ComboBoxBackground", "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed" })
            yield return (key, "MeltField");
        // 既定の文字は、ライトで黒・ダークで白。項目名 (MeltInk) より目立たないようにそろえる
        foreach (var key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused", "ComboBoxForeground", "ComboBoxForegroundPointerOver", "ComboBoxForegroundPressed" })
            yield return (key, "MeltInk");
    }

    public static void Apply(Application app)
    {
        foreach (var (variant, pick) in new[] { (ThemeVariant.Light, 0), (ThemeVariant.Dark, 1) })
        {
            var dictionary = new ResourceDictionary();
            var colors = Colors.ToDictionary(c => c.Key, c => Color.Parse(pick == 0 ? c.Light : c.Dark));
            foreach (var (key, color) in colors) dictionary[key] = new SolidColorBrush(color);
            foreach (var (key, melt) in FluentOverrides()) dictionary[key] = new SolidColorBrush(colors[melt]);
            app.Resources.ThemeDictionaries[variant] = dictionary;
        }
        app.Resources["ControlCornerRadius"] = new CornerRadius(ControlRadius);
        app.Resources["OverlayCornerRadius"] = new CornerRadius(CardRadius);
        foreach (var style in Styles()) app.Styles.Add(style);
    }

    private static DynamicResourceExtension Brush(string key) => new(key);

    /// <summary>テーマで変わる色を、リソースの名前で部品に結び付ける (コードで作る部品用。スタイルでは <see cref="Brush"/>)。</summary>
    public static void Bind(AvaloniaObject target, AvaloniaProperty property, string key)
    {
        if (target is IResourceHost host) target.Bind(property, host.GetResourceObservable(key));
    }

    private static IEnumerable<IStyle> Styles()
    {
        yield return new Style(x => x.OfType<Window>())
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brush("MeltBackground")),
                new Setter(TemplatedControl.ForegroundProperty, Brush("MeltInk")),
            },
        };
        // ボタンは線を付けず、面の色だけで見せる (FluentAvalonia の既定の線は、下が濃いグラデーションで立体に見える)
        yield return new Style(x => x.OfType<Button>())
        {
            Setters = { new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)) },
        };
        // 独立したまとまり (辞書の登録欄・図など) のカード
        yield return new Style(x => x.OfType<Border>().Class("card"))
        {
            Setters =
            {
                new Setter(Border.PaddingProperty, new Thickness(RowGutter, 14)),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(CardRadius)),
                new Setter(Border.BorderThicknessProperty, new Thickness(1)),
                new Setter(Border.BackgroundProperty, Brush("MeltCard")),
                new Setter(Border.BorderBrushProperty, Brush("MeltLine")),
            },
        };
        // 設定の行を縦に並べるカード (<see cref="Pages.Section"/>)。行は区切りの線で分け、カードは分類に 1 枚にする (1 項目 1 枚にすると、線と角が項目の数だけ並ぶ)。
        yield return new Style(x => x.OfType<Border>().Class("section"))
        {
            Setters =
            {
                new Setter(Border.CornerRadiusProperty, new CornerRadius(CardRadius)),
                new Setter(Border.BorderThicknessProperty, new Thickness(1)),
                new Setter(Border.BackgroundProperty, Brush("MeltCard")),
                new Setter(Border.BorderBrushProperty, Brush("MeltLine")),
            },
        };
        // 縁の内側の角で切り抜く。section を切り抜くと外側の角になり、押せる行の地が角の線を隠す
        yield return new Style(x => x.OfType<Border>().Class("sectionBody"))
        {
            Setters =
            {
                new Setter(Border.CornerRadiusProperty, new CornerRadius(CardRadius - 1)),
                new Setter(Visual.ClipToBoundsProperty, true),
            },
        };
        // 行の高さは最小 48 (部品の高さ 32 の上下に 8)。説明の行数と、スイッチの高さで伸びる
        yield return new Style(x => x.OfType<Border>().Class("row"))
        {
            Setters =
            {
                new Setter(Border.PaddingProperty, new Thickness(RowGutter, 10)),
                new Setter(Layoutable.MinHeightProperty, 48.0),
                new Setter(Border.BorderBrushProperty, Brush("MeltLine")),
            },
        };
        // 押すと別のページを開く行。通常の行と区別できるように、乗せたら水色の地にする (通常の行は乗せても変えない)
        yield return new Style(x => x.OfType<Button>().Class("rowButton"))
        {
            Setters =
            {
                new Setter(TemplatedControl.PaddingProperty, new Thickness(RowGutter, 10)),
                new Setter(Layoutable.MinHeightProperty, 48.0),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(0)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderBrushProperty, Brush("MeltLine")),
                new Setter(Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
            },
        };
        foreach (var (state, key) in new[] { (":pointerover", "MeltRowHover"), (":pressed", "MeltRowPressed") })
        {
            yield return new Style(x => x.OfType<Button>().Class("rowButton").Class(state).Template().OfType<ContentPresenter>())
            {
                // 線も指定する: 指定しないと、FluentAvalonia のボタンの線 (グラデーション) が区切りの線に出る
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brush(key)),
                    new Setter(ContentPresenter.BorderBrushProperty, Brush("MeltLine")),
                    new Setter(ContentPresenter.ForegroundProperty, Brush("MeltButtonInk")),
                },
            };
        }
        // ページの中身: 広い窓でも 1 行が長くなりすぎないように、幅に上限を付ける。
        // 左に寄せると、カードの幅がページごとにいちばん長い文字に合わせて変わるので、窓の幅に広げる (上限を超えた窓では中央に寄る)
        yield return new Style(x => x.OfType<StackPanel>().Class("page"))
        {
            Setters =
            {
                new Setter(Layoutable.MarginProperty, new Thickness(PageGutter, 20, PageGutter, 32)),
                new Setter(Layoutable.MaxWidthProperty, 880.0),
                new Setter(StackPanel.SpacingProperty, 12.0),
            },
        };
        // 入力プレビュー・ポップアップの下の帯。左の一覧と同じ桜色の地で、ページを打って試す場所として分ける
        yield return new Style(x => x.OfType<Border>().Class("preview"))
        {
            Setters =
            {
                new Setter(Border.PaddingProperty, new Thickness(PageGutter, 10)),
                new Setter(Border.BorderThicknessProperty, new Thickness(0, 1, 0, 0)),
                new Setter(Border.BackgroundProperty, Brush("MeltSidebar")),
                new Setter(Border.BorderBrushProperty, Brush("MeltLine")),
            },
        };
        yield return new Style(x => x.OfType<Border>().Class("sidebar"))
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, Brush("MeltSidebar")),
                new Setter(Border.BorderBrushProperty, Brush("MeltLine")),
                new Setter(Border.BorderThicknessProperty, new Thickness(0, 0, 1, 0)),
            },
        };
        yield return new Style(x => x.OfType<Border>().Class("sidebar").Descendant().OfType<ListBox>())
        {
            Setters = { new Setter(ListBox.BackgroundProperty, Brushes.Transparent) },
        };
        // 項目の高さを WinUI 3 の NavigationViewItem の 36 にする (ListBoxItem の既定の 40 だと、既定の窓の高さで全ページが入らずスクロールする)
        yield return new Style(x => x.OfType<Border>().Class("sidebar").Descendant().OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(Layoutable.MinHeightProperty, 36.0),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 0)),
            },
        };
        yield return new Style(x => x.OfType<Border>().Class("sidebar").Descendant().OfType<ListBoxItem>().Template().OfType<ContentPresenter>())
        {
            Setters =
            {
                new Setter(ContentPresenter.CornerRadiusProperty, new CornerRadius(ControlRadius)),
                new Setter(ContentPresenter.ForegroundProperty, Brush("MeltInk")),
            },
        };
        yield return new Style(x => Selected(x, hover: false).Descendant().OfType<TextBlock>())
        {
            Setters = { new Setter(TextBlock.FontWeightProperty, FontWeight.SemiBold) },
        };
        // ページのアイコンの台 (<see cref="MainWindow.Tile"/>)。左の一覧では 26、ページの見出しでは 40
        yield return new Style(x => x.OfType<Border>().Class("tile"))
        {
            Setters =
            {
                new Setter(Layoutable.WidthProperty, 26.0),
                new Setter(Layoutable.HeightProperty, 26.0),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(7)),
            },
        };
        yield return new Style(x => x.OfType<Border>().Class("tile").Class("large"))
        {
            Setters =
            {
                new Setter(Layoutable.WidthProperty, 40.0),
                new Setter(Layoutable.HeightProperty, 40.0),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(10)),
                new Setter(Border.BackgroundProperty, Brush("MeltHeaderTile")),
            },
        };
        yield return new Style(x => x.OfType<Border>().Class("tile").Child().OfType<FASymbolIcon>())
        {
            Setters = { new Setter(FASymbolIcon.FontSizeProperty, 15.0) },
        };
        yield return new Style(x => x.OfType<Border>().Class("tile").Class("large").Child().OfType<FASymbolIcon>())
        {
            Setters =
            {
                new Setter(FASymbolIcon.FontSizeProperty, 22.0),
                new Setter(FASymbolIcon.ForegroundProperty, Brush("MeltHeaderTileInk")),
            },
        };
        // 左の一覧の行の色 (primary・secondary)。ふだんはアイコンだけに付き、乗せると行の地にも付き、選ぶと文字にも付けてアイコンの台を塗りつぶす
        // (後に書いたスタイルが優先なので、ふだん → 乗せたとき → 選んでいるとき → 選んでいる行に乗せたとき の順に置く)
        foreach (var (tone, nav) in new[] { ("primary", "MeltNavPrimary"), ("secondary", "MeltNavSecondary") })
        {
            yield return new Style(x => NavigationItem(x).Class(tone).Descendant().OfType<FASymbolIcon>())
            {
                Setters = { new Setter(FASymbolIcon.ForegroundProperty, Brush(nav + "Icon")) },
            };
            yield return new Style(x => NavigationItem(x).Class(tone).Class(":pointerover").Template().OfType<ContentPresenter>())
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brush(nav + "Hover")),
                    new Setter(ContentPresenter.ForegroundProperty, Brush("MeltInk")),
                },
            };
            yield return new Style(x => NavigationItem(x).Class(tone).Class(":pointerover").Descendant().OfType<FASymbolIcon>())
            {
                Setters = { new Setter(FASymbolIcon.ForegroundProperty, Brush(nav + "SelectedInk")) },
            };
            foreach (var (hover, key) in new[] { (false, nav + "Selected"), (true, nav + "SelectedHover") })
            {
                yield return new Style(x => Selected(x, hover).Class(tone).Template().OfType<ContentPresenter>())
                {
                    Setters =
                    {
                        new Setter(ContentPresenter.BackgroundProperty, Brush(key)),
                        new Setter(ContentPresenter.ForegroundProperty, Brush(nav + "SelectedInk")),
                    },
                };
            }
            yield return new Style(x => Selected(x, hover: false).Class(tone).Descendant().OfType<Border>().Class("tile"))
            {
                Setters = { new Setter(Border.BackgroundProperty, Brush(nav + "TileSelected")) },
            };
            yield return new Style(x => Selected(x, hover: false).Class(tone).Descendant().OfType<FASymbolIcon>())
            {
                Setters = { new Setter(FASymbolIcon.ForegroundProperty, Brush(nav + "TileSelectedInk")) },
            };
        }
        // キーの名前を出すキーキャップ (<see cref="Pages.Keycap"/>)
        yield return new Style(x => x.OfType<Border>().Class("keycap"))
        {
            Setters =
            {
                new Setter(Layoutable.MinWidthProperty, 28.0),
                new Setter(Layoutable.MinHeightProperty, 26.0),
                new Setter(Border.PaddingProperty, new Thickness(8, 2)),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(6)),
                new Setter(Border.BorderThicknessProperty, new Thickness(1)),
                new Setter(Border.BackgroundProperty, Brush("MeltKeyFace")),
                new Setter(Border.BorderBrushProperty, Brush("MeltKeyEdge")),
            },
        };
        yield return new Style(x => x.OfType<Border>().Class("keycap").Child().OfType<TextBlock>())
        {
            Setters =
            {
                new Setter(TextBlock.FontSizeProperty, 12.5),
                new Setter(TextBlock.FontWeightProperty, FontWeight.SemiBold),
                new Setter(Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Center),
                new Setter(Layoutable.VerticalAlignmentProperty, VerticalAlignment.Center),
            },
        };
        // FluentAvalonia の ListBoxItem の左の縦線は出さない: 選んでいることは、地・文字の太さ・塗りつぶした台で分かる
        yield return new Style(x => Selected(x, hover: false).Template().Name("SelectionIndicator"))
        {
            Setters = { new Setter(Visual.OpacityProperty, 0.0) },
        };
        // まとまりのページの上の「← 分類」(押すと分類のページに戻る)。リンクの水色にし、見出しと区別する
        yield return new Style(x => x.OfType<Button>().Class("back"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(6, 0)),
                // 押しやすい高さ (ボタン・入力欄と同じ 32)。左の余白の分だけ左にずらし、矢印の頭を見出しの頭にそろえる
                new Setter(Layoutable.MinHeightProperty, 32.0),
                new Setter(Layoutable.MarginProperty, new Thickness(-6, 0, 0, 0)),
                new Setter(TemplatedControl.ForegroundProperty, Brush("MeltAccent")),
            },
        };
        foreach (var state in new[] { ":pointerover", ":pressed" })
        {
            yield return new Style(x => x.OfType<Button>().Class("back").Class(state).Template().OfType<ContentPresenter>())
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brush("MeltRowHover")),
                    new Setter(ContentPresenter.ForegroundProperty, Brush("MeltAccent")),
                },
            };
        }
        // 文字の大きさの段: ページの見出し 24 > カードの外の見出し 16 > 項目名・本文 14 > 説明 13
        yield return new Style(x => x.OfType<TextBlock>().Class("pageHeader"))
        {
            Setters =
            {
                new Setter(TextBlock.FontSizeProperty, 24.0),
                new Setter(TextBlock.FontWeightProperty, FontWeight.SemiBold),
            },
        };
        yield return new Style(x => x.OfType<TextBlock>().Class("sectionHeader"))
        {
            Setters =
            {
                new Setter(TextBlock.FontSizeProperty, 16.0),
                new Setter(TextBlock.FontWeightProperty, FontWeight.SemiBold),
                new Setter(Layoutable.MarginProperty, new Thickness(0, 8, 0, 0)),
            },
        };
        yield return new Style(x => x.Is<TextBlock>().Class("itemTitle"))
        {
            Setters =
            {
                new Setter(TextBlock.FontWeightProperty, FontWeight.SemiBold),
                new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap),
            },
        };
        yield return new Style(x => x.Is<TextBlock>().Class("hint"))
        {
            Setters =
            {
                new Setter(TextBlock.ForegroundProperty, Brush("MeltMuted")),
                new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap),
                new Setter(TextBlock.FontSizeProperty, 13.0),
            },
        };
        yield return new Style(x => x.Is<TextBlock>().Class("error"))
        {
            Setters = { new Setter(TextBlock.ForegroundProperty, Brush("MeltError")) },
        };
    }

    private static Selector NavigationItem(Selector? x) => x.OfType<Border>().Class("sidebar").Descendant().OfType<ListBoxItem>();

    private static Selector Selected(Selector? x, bool hover)
    {
        var item = NavigationItem(x).Class(":selected");
        return hover ? item.Class(":pointerover") : item;
    }
}
