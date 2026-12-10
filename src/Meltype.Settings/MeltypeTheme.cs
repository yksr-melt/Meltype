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

namespace Meltype.SettingsApp;

/// <summary>
/// Meltype の色 (ロゴと Web サイトの水色) と、カードの見た目。
/// 色はライト / ダークごとに <see cref="Resources"/> に置き、部品は名前 (Melt…) で引く (OS のテーマを切り替えたら変わる)。
/// 値は Web サイトの色 (web/public/assets/css/site.css の --sky など) と同じ。
/// </summary>
internal static class MeltypeTheme
{
    public static readonly Color Sky = Color.Parse("#3AAEE8");

    private static readonly (string Key, string Light, string Dark)[] Colors =
    [
        ("MeltBackground", "#F6FBFF", "#0D1424"),
        ("MeltSidebar", "#EEF7FE", "#111A2E"),
        ("MeltCard", "#FFFFFF", "#17203A"),
        ("MeltCardHover", "#F2F9FE", "#1C2744"),
        ("MeltLine", "#E3E8F8", "#2A3657"),
        ("MeltInk", "#1F2A44", "#F3F6FC"),
        ("MeltMuted", "#5D6984", "#A3AEC7"),
        ("MeltSkyDeep", "#1679B8", "#7FD0F5"),
        ("MeltSkySoft", "#E5F5FD", "#15304A"),
        // ページのアイコンの地 (MeltTile…) と、その上のアイコン (MeltTile…Ink)。ロゴの水色・ペリウィンクル・ピンクと、それに合うミント
        ("MeltTileSky", "#DDF1FC", "#173A55"),
        ("MeltTileSkyInk", "#1679B8", "#8FD3F7"),
        ("MeltTilePeri", "#E6EBFD", "#262F5C"),
        ("MeltTilePeriInk", "#4A63C9", "#AFC0FF"),
        ("MeltTilePink", "#FFE3EE", "#4A2135"),
        ("MeltTilePinkInk", "#C2336A", "#FFAACB"),
        ("MeltTileMint", "#DDF5EC", "#183F35"),
        ("MeltTileMintInk", "#1E8A63", "#86DDBB"),
    ];

    /// <summary>ページのアイコンの地の色 (MeltTile… の名前)。</summary>
    public enum Tone { Sky, Peri, Pink, Mint }

    public static void Apply(Application app)
    {
        foreach (var (variant, pick) in new[] { (ThemeVariant.Light, 0), (ThemeVariant.Dark, 1) })
        {
            var dictionary = new ResourceDictionary();
            foreach (var (key, light, dark) in Colors) dictionary[key] = new SolidColorBrush(Color.Parse(pick == 0 ? light : dark));
            app.Resources.ThemeDictionaries[variant] = dictionary;
        }
        foreach (var style in Styles()) app.Styles.Add(style);
    }

    private static DynamicResourceExtension Brush(string key) => new(key);

    private static IEnumerable<IStyle> Styles()
    {
        yield return new Style(x => x.OfType<Window>())
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brush("MeltBackground")),
            },
        };
        // 項目のカード。線を淡い青にする
        yield return new Style(x => x.OfType<Border>().Class("card"))
        {
            Setters =
            {
                new Setter(Border.PaddingProperty, new Thickness(18, 12)),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(12)),
                new Setter(Border.BorderThicknessProperty, new Thickness(1)),
                new Setter(Border.BackgroundProperty, Brush("MeltCard")),
                new Setter(Border.BorderBrushProperty, Brush("MeltLine")),
            },
        };
        // 別の窓を開くカード (SettingsPage.GroupCard)。押せることが分かるように、乗せたら色を変える
        yield return new Style(x => x.OfType<Button>().Class("cardButton"))
        {
            Setters =
            {
                new Setter(TemplatedControl.PaddingProperty, new Thickness(18, 12)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(12)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.BackgroundProperty, Brush("MeltCard")),
                new Setter(TemplatedControl.BorderBrushProperty, Brush("MeltLine")),
                new Setter(Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
            },
        };
        foreach (var state in new[] { ":pointerover", ":pressed" })
        {
            yield return new Style(x => x.OfType<Button>().Class("cardButton").Class(state).Template().OfType<ContentPresenter>())
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brush(state == ":pressed" ? "MeltSkySoft" : "MeltCardHover")),
                    new Setter(ContentPresenter.BorderBrushProperty, Brush("MeltLine")),
                    new Setter(ContentPresenter.ForegroundProperty, Brush("MeltInk")),
                },
            };
        }
        // 1 枚のカードにまとめた項目 (SettingsPage.Cards)。項目は縁を消し、2 つ目からは上に区切りの線を引く。
        // 角の丸みからはみ出さないように中を切る (押せる項目は、乗せると地の色が変わる)
        yield return new Style(x => x.OfType<Border>().Class("cardGroup"))
        {
            Setters =
            {
                new Setter(Border.CornerRadiusProperty, new CornerRadius(12)),
                new Setter(Border.BorderThicknessProperty, new Thickness(1)),
                new Setter(Border.BackgroundProperty, Brush("MeltCard")),
                new Setter(Border.BorderBrushProperty, Brush("MeltLine")),
                new Setter(Visual.ClipToBoundsProperty, true),
            },
        };
        yield return new Style(x => x.OfType<StackPanel>().Class("rows").Child().OfType<Border>().Class("card"))
        {
            Setters =
            {
                new Setter(Border.CornerRadiusProperty, new CornerRadius(0)),
                new Setter(Border.BorderThicknessProperty, new Thickness(0, 1, 0, 0)),
                new Setter(Border.BackgroundProperty, Brushes.Transparent),
            },
        };
        yield return new Style(x => x.OfType<StackPanel>().Class("rows").Child().OfType<Button>().Class("cardButton"))
        {
            Setters =
            {
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(0)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0, 1, 0, 0)),
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
            },
        };
        yield return new Style(x => x.OfType<StackPanel>().Class("rows").Child().Is<Control>().NthChild(0, 1))
        {
            Setters = { new Setter(Border.BorderThicknessProperty, new Thickness(0)) },
        };
        // ページの中身: 広い窓でも 1 行が長くなりすぎないように、幅に上限を付ける。
        // 左に寄せると、カードの幅がページごとにいちばん長い文字に合わせて変わるので、窓の幅に広げる (上限を超えた窓では中央に寄る)
        yield return new Style(x => x.OfType<StackPanel>().Class("page"))
        {
            Setters =
            {
                new Setter(Layoutable.MarginProperty, new Thickness(32, 24)),
                new Setter(Layoutable.MaxWidthProperty, 880.0),
            },
        };
        // 上のページがスクロールしても境目が分かるように、線で区切る。左右の余白は page にそろえる
        yield return new Style(x => x.OfType<Border>().Class("preview"))
        {
            Setters =
            {
                new Setter(Border.PaddingProperty, new Thickness(32, 12)),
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
            },
        };
        // 選んでいるページは、水色の地に濃い水色の文字
        foreach (var state in new[] { ":selected", ":selected:pointerover" })
        {
            yield return new Style(x => x.OfType<Border>().Class("sidebar").Descendant().OfType<ListBoxItem>().Class(state).Template().OfType<ContentPresenter>())
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brush("MeltSkySoft")),
                    new Setter(ContentPresenter.ForegroundProperty, Brush("MeltSkyDeep")),
                },
            };
        }
        // まとまりのページの上の、分類の名前 (押すと分類のページに戻る)。見出しと同じ大きさで、薄い色にする
        yield return new Style(x => x.OfType<Button>().Class("breadcrumb"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
                new Setter(TemplatedControl.FontSizeProperty, 24.0),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
                new Setter(TemplatedControl.ForegroundProperty, Brush("MeltMuted")),
            },
        };
        foreach (var state in new[] { ":pointerover", ":pressed" })
        {
            yield return new Style(x => x.OfType<Button>().Class("breadcrumb").Class(state).Template().OfType<ContentPresenter>())
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent),
                    new Setter(ContentPresenter.ForegroundProperty, Brush("MeltSkyDeep")),
                },
            };
        }
        yield return new Style(x => x.OfType<TextBlock>().Class("pageHeader"))
        {
            Setters =
            {
                new Setter(TextBlock.FontSizeProperty, 24.0),
                new Setter(TextBlock.FontWeightProperty, FontWeight.SemiBold),
                new Setter(Layoutable.MarginProperty, new Thickness(0, 0, 0, 8)),
            },
        };
        yield return new Style(x => x.Is<TextBlock>().Class("hint"))
        {
            Setters =
            {
                new Setter(TextBlock.ForegroundProperty, Brush("MeltMuted")),
                new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap),
                new Setter(TextBlock.FontSizeProperty, 12.0),
            },
        };
    }
}
