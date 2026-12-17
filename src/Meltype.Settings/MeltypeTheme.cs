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
/// 色には役割を持たせる: ピンクは「今いる場所」(左の一覧で選んでいるページ)、水色は「押せる・変えられるもの」(スイッチ・リンク・フォーカス)。
/// ロゴの雪の結晶 (水色) と M (ピンク) の関係と同じ。ライトの地と線は淡い水色・桜色・ピンクにし、文字と操作の色はそれより濃くして、地と競わないようにする。
/// 色はライト / ダークごとに <see cref="Colors"/> に置き、部品は名前 (Melt…) で引く (OS のテーマを切り替えたら変わる)。
/// 文字と操作の色は、置く地のどれに対しても WCAG 2.2 AA (文字 4.5:1・部品 3:1) を満たす値にする (docs/dev/VISUAL_DESIGN.md)。
/// </summary>
internal static class MeltypeTheme
{
    /// <summary>打鍵数の図の水色 (ロゴの水色を少し淡くしたもの)。図の色はテーマで変えない (KeyCountPage)。</summary>
    public static readonly Color Sky = Color.Parse("#4FB9EE");

    /// <summary>ボタン・入力欄の角。カード (<see cref="CardRadius"/>) より小さくし、入れ物と押すものを形で分ける。</summary>
    public const double ControlRadius = 5;

    public const double CardRadius = 8;

    /// <summary>ページの左右の余白。</summary>
    public const double PageGutter = 24;

    /// <summary>カードの中の行の左右の余白。カードの外の見出し・説明の頭と、行の文字の頭をそろえる値ではない (カードの線の内側に余白を取る)。</summary>
    public const double RowGutter = 16;

    private static readonly (string Key, string Light, string Dark)[] Colors =
    [
        // ページの地。ライトは淡い水色 (雪)、左の一覧は淡い桜色で、ロゴの 2 色を画面の地に敷く
        ("MeltBackground", "#F7FBFE", "#191722"),
        // 左の一覧と入力プレビューの地。淡い桜色で、Meltype の画面と分かるようにする
        ("MeltSidebar", "#FFF2F7", "#251E2C"),
        ("MeltCard", "#FFFFFF", "#242130"),
        // 押せる行 (まとまりのページを開く行) に乗せたとき・押したとき。押せるものは水色
        ("MeltCardHover", "#EAF4FC", "#2B3547"),
        ("MeltCardPressed", "#D8ECF8", "#35435A"),
        // カードの線と、カードの中の行の区切り。ライトは淡いピンク。装飾の線なので 3:1 は要らない (押せる部品の境目は MeltControlLine が担う)
        ("MeltLine", "#FFDDE9", "#3A3C4D"),
        ("MeltInk", "#282536", "#F5F3FA"),
        // 説明の文字。ライトはページの地で 6.3:1、乗せた行の地でも 5.8:1
        ("MeltMuted", "#605B70", "#BEB9CF"),
        // 押せる・変えられるものの濃い水色 (確定のボタン・リンク・フォーカス)。文字にも使うので、ライトは白の文字を載せて 5.9:1
        ("MeltSkyDeep", "#09699C", "#80D4FF"),
        ("MeltOnSky", "#FFFFFF", "#112333"),
        ("MeltSkyDeepHover", "#0B5E8B", "#9ADDFF"),
        ("MeltSkyDeepPressed", "#0A527A", "#6CC9F7"),
        // スイッチ・チェックの ON。文字を載せないので、ロゴの水色に近い明るさにする (部品の 3:1 を、白い地 3.4:1・押せる行の地 3.1:1 で満たす)
        ("MeltSwitch", "#1092D6", "#80D4FF"),
        ("MeltSwitchHover", "#0F86C4", "#9ADDFF"),
        ("MeltSwitchPressed", "#1687C2", "#6CC9F7"),
        // 入力欄・プルダウンの線。押せる部品の境目なので 3:1 を満たす (カードの線 MeltLine は装飾なので薄い)
        ("MeltControlLine", "#807A90", "#918DA6"),
        // 選んでいるページ: 淡いピンクの地に濃いピンクの文字 (ライト 5.5:1)
        ("MeltPinkSoft", "#FFE2EE", "#4D263D"),
        ("MeltPinkSoftHover", "#FFD6E7", "#5A2C47"),
        ("MeltPinkDeep", "#A52C60", "#FFACCC"),
        // 選んでいる印 (左のしおりと、アイコンのキーの下の縁)。ロゴのピンクより濃くし、淡いピンクの地の上でも 3:1 を超える
        ("MeltBookmark", "#D2457A", "#FF8AB4"),
        // キーキャップ (選んでいるページのアイコン・キーの名前) の面と縁
        ("MeltKeyFace", "#FFFFFF", "#2A2E3D"),
        ("MeltKeyEdge", "#CFCBDA", "#4A4D60"),
        // 左の一覧の、選んでいないページのアイコン。ライトは水色 (一覧の地で 3.9:1。名前の文字が並ぶので、アイコンは部品の 3:1 でよい)
        ("MeltIcon", "#2380BC", "#99BED8"),
        ("MeltError", "#B1263C", "#FFA599"),
        // 図 (打鍵数) の 0 のマス・空の帯
        ("MeltEmpty", "#F1EEF4", "#2E2A3A"),
        // ページの見出しのアイコン: 水色のキーキャップ (左の一覧の選択はピンクなので、ロゴの 2 色が並ぶ)
        ("MeltTile", "#DDF1FC", "#173A55"),
        ("MeltTileEdge", "#8DCDF0", "#2D6A93"),
        ("MeltTileInk", "#09699C", "#80D4FF"),
    ];

    /// <summary>
    /// FluentAvalonia の部品の色の上書き (テーマごと)。確定のボタンと入力欄のフォーカスの線を MeltSkyDeep、スイッチとチェックを MeltSwitch、入力欄の線を MeltControlLine にする。
    /// アクセントの色 (CustomAccentColor) だけで決めると、FluentAvalonia が明るさを変えた色を作り、ライトの白い地で 3:1 に届かない。
    /// </summary>
    private static IEnumerable<(string Key, string Melt)> FluentOverrides()
    {
        foreach (var (suffix, deep, @switch) in new[] { ("", "MeltSkyDeep", "MeltSwitch"), ("PointerOver", "MeltSkyDeepHover", "MeltSwitchHover"), ("Pressed", "MeltSkyDeepPressed", "MeltSwitchPressed") })
        {
            yield return ("AccentButtonBackground" + suffix, deep);
            yield return ("AccentButtonBorderBrush" + suffix, deep);
            yield return ("AccentButtonForeground" + suffix, "MeltOnSky");
            yield return ("ToggleSwitchFillOn" + suffix, @switch);
            yield return ("ToggleSwitchStrokeOn" + suffix, @switch);
            yield return ("ToggleSwitchKnobFillOn" + suffix, "MeltOnSky");
            yield return ("CheckBoxCheckBackgroundFillChecked" + suffix, @switch);
            yield return ("CheckBoxCheckBackgroundStrokeChecked" + suffix, @switch);
            // FluentAvalonia のチェックの記号は半透明の白で、押したときの水色の地では 3:1 に届かない
            yield return ("CheckBoxCheckGlyphForegroundChecked" + suffix, "MeltOnSky");
        }
        // 開いたプルダウンで選んでいる項目の印。FluentAvalonia の既定 (アクセントから作る淡い水色) は、白い地で 3:1 に届かない
        yield return ("ComboBoxItemPillFillBrush", "MeltSkyDeep");
        yield return ("TextControlBorderBrushFocused", "MeltSkyDeep");
        foreach (var key in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "ComboBoxBorderBrush", "ComboBoxBorderBrushPointerOver" })
            yield return (key, "MeltControlLine");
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
        // Fluent の既定 (4・8) より少しだけ丸める。大きく丸めるとカード・ボタン・入力欄の形がそろって、押せるものと入れ物の区別が付かなくなる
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
            },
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
        // 押せる行の地が角からはみ出さないように切り抜く
        yield return new Style(x => x.OfType<Border>().Class("section"))
        {
            Setters =
            {
                new Setter(Border.CornerRadiusProperty, new CornerRadius(CardRadius)),
                new Setter(Border.BorderThicknessProperty, new Thickness(1)),
                new Setter(Border.BackgroundProperty, Brush("MeltCard")),
                new Setter(Border.BorderBrushProperty, Brush("MeltLine")),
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
        foreach (var (state, key) in new[] { (":pointerover", "MeltCardHover"), (":pressed", "MeltCardPressed") })
        {
            yield return new Style(x => x.OfType<Button>().Class("rowButton").Class(state).Template().OfType<ContentPresenter>())
            {
                // 線も指定する: 指定しないと、FluentAvalonia のボタンの線 (グラデーション) が区切りの線に出る
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brush(key)),
                    new Setter(ContentPresenter.BorderBrushProperty, Brush("MeltLine")),
                    new Setter(ContentPresenter.ForegroundProperty, Brush("MeltInk")),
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
            Setters = { new Setter(ContentPresenter.CornerRadiusProperty, new CornerRadius(6)) },
        };
        // 選んでいないページのアイコンは灰色にし、色は選んでいるページだけに付ける
        yield return new Style(x => x.OfType<Border>().Class("sidebar").Descendant().OfType<FASymbolIcon>())
        {
            Setters = { new Setter(FASymbolIcon.ForegroundProperty, Brush("MeltIcon")) },
        };
        // 選んでいるページは、淡いピンクの地に濃いピンクの文字とアイコン。乗せたときは地を少し濃くする
        foreach (var (hover, key) in new[] { (false, "MeltPinkSoft"), (true, "MeltPinkSoftHover") })
        {
            yield return new Style(x => Selected(x, hover).Template().OfType<ContentPresenter>())
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brush(key)),
                    new Setter(ContentPresenter.ForegroundProperty, Brush("MeltPinkDeep")),
                },
            };
        }
        yield return new Style(x => Selected(x, hover: false).Descendant().OfType<FASymbolIcon>())
        {
            Setters = { new Setter(FASymbolIcon.ForegroundProperty, Brush("MeltPinkDeep")) },
        };
        yield return new Style(x => Selected(x, hover: false).Descendant().OfType<TextBlock>())
        {
            Setters = { new Setter(TextBlock.FontWeightProperty, FontWeight.SemiBold) },
        };
        // アイコンの台 (<see cref="MainWindow.NavigationItem"/>)。選んでいるページだけ、白いキーの面とピンクの下の縁でキーキャップにする
        // (16 ページすべてに色の台を付けると、色が何も意味しない模様になる)。縁の太さは選んでいなくても取り、選んだときに文字が動かないようにする
        yield return new Style(x => x.OfType<Border>().Class("navIcon"))
        {
            Setters =
            {
                new Setter(Layoutable.WidthProperty, 26.0),
                new Setter(Layoutable.HeightProperty, 26.0),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(6)),
                new Setter(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 2)),
                new Setter(Border.BorderBrushProperty, Brushes.Transparent),
            },
        };
        yield return new Style(x => Selected(x, hover: false).Descendant().OfType<Border>().Class("navIcon"))
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, Brush("MeltKeyFace")),
                new Setter(Border.BorderBrushProperty, Brush("MeltBookmark")),
            },
        };
        // キーの名前を出すキーキャップ (<see cref="Pages.Keycap"/>)
        yield return new Style(x => x.OfType<Border>().Class("keycap"))
        {
            Setters =
            {
                new Setter(Layoutable.MinWidthProperty, 28.0),
                new Setter(Layoutable.MinHeightProperty, 26.0),
                new Setter(Border.PaddingProperty, new Thickness(8, 2)),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(ControlRadius)),
                new Setter(Border.BorderThicknessProperty, new Thickness(1, 1, 1, 2)),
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
        // 選んでいる印 (FluentAvalonia の ListBoxItem の左の縦線) は、しおりのピンクにする (地のピンクと印の水色が並ばないように)
        foreach (var hover in new[] { false, true })
        {
            yield return new Style(x => Selected(x, hover).Template().Name("SelectionIndicator"))
            {
                Setters = { new Setter(Avalonia.Controls.Shapes.Shape.FillProperty, Brush("MeltBookmark")) },
            };
        }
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
                new Setter(TemplatedControl.ForegroundProperty, Brush("MeltSkyDeep")),
            },
        };
        foreach (var state in new[] { ":pointerover", ":pressed" })
        {
            yield return new Style(x => x.OfType<Button>().Class("back").Class(state).Template().OfType<ContentPresenter>())
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brush("MeltCardHover")),
                    new Setter(ContentPresenter.ForegroundProperty, Brush("MeltSkyDeep")),
                },
            };
        }
        // 文字の大きさの段: ページの見出し 22 > カードの外の見出し 16 > 項目名・本文 14 > 説明 13
        yield return new Style(x => x.OfType<TextBlock>().Class("pageHeader"))
        {
            Setters =
            {
                new Setter(TextBlock.FontSizeProperty, 22.0),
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

    private static Selector Selected(Selector? x, bool hover)
    {
        var item = x.OfType<Border>().Class("sidebar").Descendant().OfType<ListBoxItem>().Class(":selected");
        return hover ? item.Class(":pointerover") : item;
    }
}
