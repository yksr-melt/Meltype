// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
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
/// Meltype の色と、カードの見た目。パステルのピンクと水色で、角を大きく丸めた「ふんわり」した見た目にする。
/// 地は淡い水色、左の一覧は淡いピンク、選んでいるページはピンク、スイッチなどのアクセントは水色。
/// 色はライト / ダークごとに <see cref="Resources"/> に置き、部品は名前 (Melt…) で引く (OS のテーマを切り替えたら変わる)。
/// </summary>
internal static class MeltypeTheme
{
    /// <summary>スイッチ・フォーカスなどのアクセントの色 (ロゴの水色を少し淡くしたもの)。</summary>
    public static readonly Color Sky = Color.Parse("#4FB9EE");

    private static readonly (string Key, string Light, string Dark)[] Colors =
    [
        ("MeltBackground", "#F7FBFE", "#16151F"),
        ("MeltSidebar", "#FFF2F7", "#211A26"),
        ("MeltCard", "#FFFFFF", "#1F1D2A"),
        ("MeltCardHover", "#FFF7FA", "#28243A"),
        ("MeltLine", "#FFDDE9", "#3D3048"),
        ("MeltInk", "#3A3348", "#F6F1F7"),
        ("MeltMuted", "#8A7F95", "#B6A9BB"),
        ("MeltSkyDeep", "#2B8CC8", "#8FD3F7"),
        // 淡い地 (リリースノートの上の帯・節の見出し・インラインコード)
        ("MeltSkySoft", "#DDF1FC", "#173A55"),
        ("MeltPinkSoft", "#FFDCE9", "#4A2338"),
        ("MeltPinkDeep", "#D2457A", "#FFB3CF"),
        // 図 (打鍵数) の 0 のマス・空の帯
        ("MeltEmpty", "#F1EEF4", "#2E2A3A"),
        // ページのアイコンの地 (MeltTile…) と、その上のアイコン (MeltTile…Ink)
        ("MeltTileSky", "#DDF1FC", "#173A55"),
        ("MeltTileSkyInk", "#2B8CC8", "#8FD3F7"),
        ("MeltTilePink", "#FFE3EE", "#4A2135"),
        ("MeltTilePinkInk", "#D2457A", "#FFAACB"),
    ];

    // 設定画面で配色を元に戻せなくなると困るので、ファイルを消せば必ず既定の色で起動できるようにする。
    private static JsonDocument? ReadTheme()
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(Config.AppPaths.DataDirectory, "theme.json"));
            return JsonDocument.Parse(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static Color ThemeColor(JsonDocument? theme, string variant, string key, string fallback)
    {
        if (theme?.RootElement is { ValueKind: JsonValueKind.Object } root &&
            root.TryGetProperty(variant, out var colors) && colors.ValueKind == JsonValueKind.Object &&
            colors.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String &&
            value.GetString() is { Length: 7 } text && text[0] == '#' && Color.TryParse(text, out var color))
            return color;
        return Color.Parse(fallback);
    }

    public static void Apply(Application app, bool customize)
    {
        using var theme = customize ? ReadTheme() : null;
        foreach (var (variant, pick) in new[] { (ThemeVariant.Light, 0), (ThemeVariant.Dark, 1) })
        {
            var dictionary = new ResourceDictionary();
            foreach (var (key, light, dark) in Colors) dictionary[key] = new SolidColorBrush(ThemeColor(theme, pick == 0 ? "Light" : "Dark", key, pick == 0 ? light : dark));
            app.Resources.ThemeDictionaries[variant] = dictionary;
        }
        // ボタン・入力欄の角も丸める (Fluent の既定は 4)
        app.Resources["ControlCornerRadius"] = new CornerRadius(10);
        app.Resources["OverlayCornerRadius"] = new CornerRadius(12);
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
        // 項目のカード。角を大きく丸め、淡いピンクの線で囲む
        yield return new Style(x => x.OfType<Border>().Class("card"))
        {
            Setters =
            {
                new Setter(Border.PaddingProperty, new Thickness(18, 12)),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(16)),
                new Setter(Border.BorderThicknessProperty, new Thickness(1.5)),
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
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(16)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1.5)),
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
                    new Setter(ContentPresenter.BackgroundProperty, Brush(state == ":pressed" ? "MeltPinkSoft" : "MeltCardHover")),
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
        // 一覧の項目は角を丸く (選んだ地が丸い札に見えるように)、左右を少し空ける
        yield return new Style(x => x.OfType<Border>().Class("sidebar").Descendant().OfType<ListBoxItem>().Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.CornerRadiusProperty, new CornerRadius(12)) },
        };
        // 選んでいるページは、ピンクの地に濃いピンクの文字
        foreach (var state in new[] { ":selected", ":selected:pointerover" })
        {
            yield return new Style(x => x.OfType<Border>().Class("sidebar").Descendant().OfType<ListBoxItem>().Class(state).Template().OfType<ContentPresenter>())
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brush("MeltPinkSoft")),
                    new Setter(ContentPresenter.ForegroundProperty, Brush("MeltPinkDeep")),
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
