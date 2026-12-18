// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Meltype.Config;

namespace Meltype.SettingsApp;

/// <summary>
/// 今の版のリリースノート。中身は設定アプリに埋め込んだ docs/release-notes/&lt;版&gt;.md (GitHub のリリースにも同じ本文を載せる)。
/// 無ければ (開発中のビルドなど) リリースのページへ案内する。
/// 「Meltype」のページから開く。更新したあとの初めての起動では、入力している Meltype (Windows は Meltype.exe、Mac・Linux は IME) が設定アプリを --release-notes で起動して出す (AppState.TakeReleaseNotes)。
/// </summary>
internal static class ReleaseNotesWindow
{
    /// <summary>updated なら「更新しました」と書き、次から自動で出さないチェック (設定「更新後にリリースノートを表示する」) を置く。</summary>
    public static async Task Show(Window owner, SettingsStore store, bool updated)
    {
        var version = ProjectInfo.CoreVersion;
        var notes = Bundled();
        var github = SettingEditors.Button("GitHub で見る", async () => await owner.Launcher.LaunchUriAsync(new Uri(ProjectInfo.ReleaseUrl(version))));
        var all = SettingEditors.Button("過去のリリースノート…", async () => await owner.Launcher.LaunchUriAsync(new Uri(ProjectInfo.ReleasesUrl)));
        var page = new StackPanel { Spacing = 12, Classes = { "page" } };
        if (notes is not null) page.Children.Add(Pages.Card(Body(notes)));
        page.Children.Add(Pages.Row(github, all));
        if (updated)
        {
            var dontShow = new CheckBox { Content = "今後表示しない", IsChecked = !store.Current.ShowReleaseNotesAfterUpdate };
            dontShow.IsCheckedChanged += (_, _) =>
                store.Edit(settings => settings.ShowReleaseNotesAfterUpdate = dontShow.IsChecked != true, store.Current.ActiveProfile);
            page.Children.Add(dontShow);
        }
        var intro = notes is null ? "この版のリリースノートは、GitHub のリリースのページで見られます。" : "新しい機能・直した不具合など、この版で変わったことです。";
        await Pages.Popup(owner, $"Meltype {version} のリリースノート", 640,
            new StackPanel { Children = { Heading(updated ? $"Meltype {version} に更新しました" : $"Meltype {version}", intro), page } });
    }

    private static string? Bundled()
    {
        using var stream = typeof(ReleaseNotesWindow).Assembly.GetManifestResourceStream("release-notes.md");
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>上の帯: 水色からピンクのグラデーションに白い水玉を散らし、真ん中に「Meltype」の文字のロゴと見出しを置く。</summary>
    private static Grid Heading(string title, string intro)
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
                new TextBlock { Text = intro, Classes = { "hint" }, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 0) },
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

    /// <summary>
    /// 版の見出しは大きく水色に、節の見出しは淡いピンクと水色の地を交互に敷き、強調は濃いピンクの太字、インラインコードは等幅で淡い水色の地に出す。
    /// 箇条書きは「・」をピンクにし、折り返した行を「・」の後ろの文字にそろえる。
    /// </summary>
    private static StackPanel Body(string markdown)
    {
        var body = new StackPanel { Spacing = 4 };
        var section = 0;
        foreach (var line in ReleaseNotesMarkdown.Parse(markdown))
        {
            var heading = line.Kind == ReleaseNotesMarkdown.LineKind.Heading;
            var text = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
            foreach (var span in line.Spans)
            {
                var run = new Run(span.Text);
                if (span.Bold) run.FontWeight = FontWeight.Bold;
                if (span.Code)
                {
                    run.FontFamily = new FontFamily("monospace");
                    run.Bind(TextElement.BackgroundProperty, text.GetResourceObservable("MeltNotesPrimarySoft"));
                }
                if (span.Bold && !heading) run.Bind(TextElement.ForegroundProperty, text.GetResourceObservable("MeltNotesSecondaryInk"));
                text.Inlines!.Add(run);
            }
            if (heading)
            {
                text.FontSize = line.HeadingLevel switch { 1 => 20, 2 => 16, 3 => 14, _ => text.FontSize };
                text.FontWeight = FontWeight.Bold;
                if (line.HeadingLevel == 2)
                {
                    // 節の見出しは、角の丸い淡い色の帯に載せる (ピンクと水色を交互に)
                    var pink = section++ % 2 == 0;
                    Themed(text, TextBlock.ForegroundProperty, pink ? "MeltNotesSecondaryInk" : "MeltNotesPrimaryInk");
                    body.Children.Add(Themed(new Border
                    {
                        Child = text,
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(10, 3),
                        Margin = new Thickness(0, 12, 0, 2),
                        HorizontalAlignment = HorizontalAlignment.Left,
                    }, Border.BackgroundProperty, pink ? "MeltNotesSecondarySoft" : "MeltNotesPrimarySoft"));
                    continue;
                }
                text.Margin = new Thickness(0, line.HeadingLevel == 1 ? 10 : 4, 0, 2);
                Themed(text, TextBlock.ForegroundProperty, "MeltNotesPrimaryInk");
            }
            if (line.Kind != ReleaseNotesMarkdown.LineKind.Bullet)
            {
                body.Children.Add(text);
                continue;
            }
            // 入れ子の箇条書きは、行頭の空白の数だけ字下げする
            var bullet = Themed(new TextBlock { Text = "・", Margin = new Thickness(line.Indent * 8, 0, 0, 0) }, TextBlock.ForegroundProperty, "MeltNotesSecondaryInk");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            Grid.SetColumn(text, 1);
            row.Children.Add(bullet);
            row.Children.Add(text);
            body.Children.Add(row);
        }
        return body;
    }

    private static T Themed<T>(T control, AvaloniaProperty property, string key) where T : Control
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }
}
