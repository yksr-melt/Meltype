// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;

namespace Meltype.SettingsApp;

/// <summary>別の窓 (リリースノート・使い方) の上の帯: 水色からピンクのグラデーションに白い水玉を散らし、真ん中に「Meltype」の文字のロゴと見出しを置く。</summary>
internal static class HeadingBand
{
    public static Grid Build(string title, string intro)
    {
        var band = new Grid { ClipToBounds = true };
        // 水玉は、左端・右端からの距離 (水玉の外側の端まで)・上からの位置・直径
        var dots = new[]
        {
            Dots(HorizontalAlignment.Left, [(-20, 84, 76), (70, 30, 24), (28, 22, 14), (118, 74, 12)]),
            Dots(HorizontalAlignment.Right, [(-16, -20, 80), (84, 52, 26), (26, 88, 18), (136, 24, 12)]),
        };
        // グラデーションの色はテーマ (ライト / ダーク) の色から作るので、テーマが変わったら作り直す。
        // 白い水玉は、ダークの暗い地では目立ちすぎるので薄くする
        void Paint()
        {
            band.Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Resource(band, "MeltNotesPrimarySoft"), 0), new GradientStop(Resource(band, "MeltNotesSecondarySoft"), 1) },
            };
            foreach (var canvas in dots) canvas.Opacity = band.ActualThemeVariant == ThemeVariant.Dark ? 0.12 : 0.43;
        }
        band.AttachedToVisualTree += (_, _) => Paint();
        band.ActualThemeVariantChanged += (_, _) => Paint();
        band.Children.AddRange(dots);
        band.Children.Add(new StackPanel
        {
            Margin = new Thickness(20, 16, 20, 14),
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new Image { Source = new Bitmap(AssetLoader.Open(new Uri("avares://MeltypeSettings/Assets/logo.png"))), Width = 220, Margin = new Thickness(0, 0, 0, 8) },
                new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = intro, Classes = { "hint" }, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) },
            },
        });
        return band;
    }

    private static Canvas Dots(HorizontalAlignment side, (double Edge, double Top, double Size)[] dots)
    {
        const double width = 220;
        var canvas = new Canvas { Width = width, HorizontalAlignment = side, IsHitTestVisible = false };
        foreach (var (edge, top, size) in dots)
        {
            var dot = new Ellipse { Width = size, Height = size, Fill = Brushes.White };
            Canvas.SetLeft(dot, side == HorizontalAlignment.Left ? edge : width - edge - size);
            Canvas.SetTop(dot, top);
            canvas.Children.Add(dot);
        }
        return canvas;
    }

    private static Color Resource(Control control, string key) =>
        control.TryFindResource(key, control.ActualThemeVariant, out var value) && value is ISolidColorBrush brush ? brush.Color : Colors.Transparent;
}
