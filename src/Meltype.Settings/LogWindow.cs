// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Meltype.Config;
using Meltype.Diagnostics;

namespace Meltype.SettingsApp;

/// <summary>
/// 入力している Meltype が書く meltype.log (設定「ファイルにログを書く」) を読んで出す窓。判定の理由を見る・不具合の報告に貼る (<see cref="AboutPage"/>) ためのもの。
/// ログは別のプロセスが書くので、1 秒ごとにファイルを見て、変わっていたら読み直す。
/// </summary>
internal static class LogWindow
{
    // 出す行数の上限。ファイルは 5 MB まで育つ (LogFile) ので、全部を 1 つの TextBlock に入れると重い
    private const int MaxLines = 2000;

    /// <summary>設定「ファイルにログを書く」のすぐ後ろに置くカード。</summary>
    public static Border Card(Window owner, SettingsStore store) =>
        Pages.ActionCard("ログ", SettingEditors.Button("開く…", async () => await Show(owner, store)),
            Pages.Hint("判定の理由・警告・エラーを見て、不具合の報告に貼り付けられます。"));

    private static async Task Show(Window owner, SettingsStore store)
    {
        var enable = SettingEditors.Button("ON にする", () => store.Edit(settings => settings.FileLog = true, store.Current.ActiveProfile, showAll: true));
        var off = Pages.Card(
            Pages.Heading("「ファイルにログを書く」が OFF です"),
            Pages.Hint("ON にすると、このあとの判定・警告・エラーをここに出します。ON にしてから、気になる操作をもう一度してください。"),
            Pages.Row(enable));
        var decisionsOnly = new CheckBox { Content = "判定・警告・エラーだけ表示" };
        var message = Pages.Message();
        var text = new SelectableTextBlock { FontFamily = new FontFamily("monospace"), TextWrapping = TextWrapping.NoWrap };
        var scroll = new ScrollViewer { Height = 420, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = text };
        var copy = SettingEditors.Button("コピー", async () =>
        {
            if (TopLevel.GetTopLevel(scroll)?.Clipboard is not { } clipboard || string.IsNullOrEmpty(text.Text)) return;
            await clipboard.SetTextAsync(text.Text);
            Pages.Show(message, "コピーしました。");
        });

        (long Length, DateTime Written, bool DecisionsOnly)? shown = null;
        void Refresh()
        {
            off.IsVisible = !store.Current.FileLog;
            var file = new FileInfo(AppPaths.LogFile);
            var now = (file.Exists ? file.Length : 0, file.Exists ? file.LastWriteTimeUtc : default, decisionsOnly.IsChecked == true);
            if (shown == now) return;
            shown = now;
            string[] lines;
            try
            {
                lines = LogFile.ReadTail(AppPaths.LogFile, MaxLines, now.Item3);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Pages.Show(message, $"ログを読めませんでした: {ex.Message}", error: true);
                return;
            }
            // 最後の行を見ていたら、新しい行が来ても最後を見たままにする
            var atEnd = scroll.Offset.Y >= scroll.Extent.Height - scroll.Viewport.Height - 1;
            text.Text = lines.Length > 0 ? string.Join('\n', lines) : "まだログがありません。";
            if (atEnd) Dispatcher.UIThread.Post(scroll.ScrollToEnd, DispatcherPriority.Background);
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Refresh();
        decisionsOnly.IsCheckedChanged += (_, _) => Refresh();
        var page = Pages.Layout("ログ", $"データフォルダーの meltype.log の最後の {MaxLines} 行です。入力した文字は設定「ログに入力した文字を残す」が ON のときだけ残ります。アプリ名なども含まれるので、貼り付ける前に中身を確かめてください。",
            off,
            new Border { Classes = { "card" }, Child = scroll },
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { decisionsOnly, copy, message } });
        page.AttachedToVisualTree += (_, _) => timer.Start();
        page.DetachedFromVisualTree += (_, _) => timer.Stop();
        Refresh();
        await Pages.Popup(owner, "Meltype のログ", 760, page);
    }
}
