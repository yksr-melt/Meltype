// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Meltype.Config;

namespace Meltype.SettingsApp;

/// <summary>
/// 今の版のリリースノート。中身は設定アプリに埋め込んだ docs/release-notes/&lt;版&gt;.md (GitHub のリリースにも同じ本文を載せる)。
/// 無ければ (開発中のビルドなど) リリースのページへ案内する。
/// 「Meltype」のページから開く。Windows では、更新したあとの初めての起動で、Meltype.exe が設定アプリを --release-notes で起動して出す。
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
        List<Control> parts =
        [
            Pages.Hint(notes is null ? "この版のリリースノートは、GitHub のリリースのページで見られます。" : "新しい機能・直した不具合など、この版で変わったことです。"),
        ];
        if (notes is not null) parts.Add(Pages.Card(Body(notes)));
        parts.Add(Pages.Row(github, all));
        if (updated)
        {
            var dontShow = new CheckBox { Content = "今後表示しない", IsChecked = !store.Current.ShowReleaseNotesAfterUpdate };
            dontShow.IsCheckedChanged += (_, _) =>
                store.Edit(settings => settings.ShowReleaseNotesAfterUpdate = dontShow.IsChecked != true, store.Current.ActiveProfile);
            parts.Add(dontShow);
        }
        await Pages.Popup(owner, $"Meltype {version} のリリースノート", 640,
            Pages.Layout(updated ? $"Meltype {version} に更新しました" : $"Meltype {version}", "", [.. parts]));
    }

    private static string? Bundled()
    {
        using var stream = typeof(ReleaseNotesWindow).Assembly.GetManifestResourceStream("release-notes.md");
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// 版の見出しは大きく水色に、節の見出しはピンクと水色を交互に、強調は濃いピンクの太字、インラインコードは等幅で出す。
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
            if (heading)
            {
                text.FontSize = line.HeadingLevel switch { 1 => 22, 2 => 17, 3 => 15, _ => text.FontSize };
                text.FontWeight = FontWeight.Bold;
                text.Margin = new Thickness(0, line.HeadingLevel <= 2 ? 10 : 4, 0, 2);
                Themed(text, TextBlock.ForegroundProperty, line.HeadingLevel == 2 && section++ % 2 == 0 ? "MeltPinkDeep" : "MeltSkyDeep");
            }
            foreach (var span in line.Spans)
            {
                var run = new Run(span.Text);
                if (span.Bold) run.FontWeight = FontWeight.Bold;
                if (span.Code) run.FontFamily = new FontFamily("monospace");
                if (span.Bold && !heading) run.Bind(TextElement.ForegroundProperty, text.GetResourceObservable("MeltPinkDeep"));
                text.Inlines!.Add(run);
            }
            if (line.Kind != ReleaseNotesMarkdown.LineKind.Bullet)
            {
                body.Children.Add(text);
                continue;
            }
            // 入れ子の箇条書きは、行頭の空白の数だけ字下げする
            var bullet = Themed(new TextBlock { Text = "・", Margin = new Thickness(line.Indent * 8, 0, 0, 0) }, TextBlock.ForegroundProperty, "MeltPinkDeep");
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
