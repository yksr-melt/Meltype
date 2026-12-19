// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Meltype.Input;

namespace Meltype.SettingsApp;

/// <summary>
/// 打鍵数・ログ: 分類の設定の下に、打鍵数 (typect / タイプ数カウンターのように、今日・キーごと・時間帯・日ごと) を図で見せる。
/// 数は、入力している Meltype が 1 分ごとに保存する keycount.json を読む (<see cref="KeyCounter"/>)。
/// typect から引き継ぐ・リセットもここで keycount.json に書く。
/// </summary>
internal static class KeyCountPage
{
    public const string Title = "打鍵数・ログ";

    public static Control Build(Window owner, Control settings)
    {
        var counter = KeyCounter.Open(Config.AppPaths.DataDirectory);
        var view = new StackPanel { Spacing = 12 };
        var message = Pages.Message();
        long shownTotal = -1;
        var shownDay = DateTime.Today;

        void Reload()
        {
            (shownTotal, shownDay) = (counter.Total, DateTime.Today);
            view.Children.Clear();
            view.Children.AddRange(Charts(counter));
        }

        // 取り込み・リセットは、keycount.json に書けたときだけ終わったと出す (書けなければ何も変えていない)
        bool Failed(Exception ex)
        {
            if (ex is not (IOException or UnauthorizedAccessException)) return false;
            Pages.Show(message, $"打鍵数を読み書きできませんでした: {ex.Message}", error: true);
            return true;
        }

        async Task Import(Func<Task<KeyCounter.ImportResult?>> read)
        {
            Pages.Show(message, "");
            KeyCounter.ImportResult? imported;
            try { imported = await read(); }
            catch (Exception ex) when (Failed(ex)) { return; }
            if (imported is not { } result) return;
            Reload();
            if (result.Duplicate) Pages.Show(message, "この内容は取り込み済みです。二重に足さないよう、何もしませんでした。");
            else if (result.Total > 0) Pages.Show(message, $"{N(result.Total)} 打を引き継ぎました (キー {result.Keys} 種類・{result.Days} 日分)。");
            else Pages.Show(message, "打鍵数を読み取れませんでした。「キー名, 回数」の形か確かめてください。", error: true);
        }

        var fromFile = SettingEditors.Button("ファイルから…", async () => await Import(async () =>
            await Pages.OpenFile(owner, "typect から引き継ぐ", "CSV・テキスト", ["*.csv", "*.txt", "*.tsv", "*.log"]) is { } bytes ? counter.ImportFile(bytes) : null));
        var fromClipboard = SettingEditors.Button("クリップボードから", async () => await Import(async () =>
        {
            var text = TopLevel.GetTopLevel(owner)?.Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;
            if (!string.IsNullOrWhiteSpace(text)) return counter.Import(text);
            Pages.Show(message, "クリップボードに読めるものがありませんでした。", error: true);
            return null;
        }));
        var reset = SettingEditors.Button("リセット…", async () =>
        {
            if (!await Dialogs.Ask(owner, "打鍵数", "打鍵数をすべて 0 に戻しますか？", ok: "0 に戻す")) return;
            try { counter.Reset(); }
            catch (Exception ex) when (Failed(ex)) { return; }
            Pages.Show(message, "打鍵数を 0 に戻しました。");
            Reload();
        });
        var lists = SettingEditors.Button("キーごと・日ごとの一覧…", async () => await Pages.Popup(owner, "打鍵数の一覧", 460, Lists(counter)));

        // 開いている間も、入力している Meltype が保存した数にする (数が変わったときと、日付が変わったときだけ作り直す)
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        refresh.Tick += (_, _) =>
        {
            counter.Refresh();
            if (counter.Total != shownTotal || DateTime.Today != shownDay) Reload();
        };
        view.AttachedToVisualTree += (_, _) => refresh.Start();
        view.DetachedFromVisualTree += (_, _) => refresh.Stop();
        Reload();

        return Pages.Layout(Title, "",
            settings,
            view,
            Pages.Card(
                Pages.Heading("typect から引き継ぐ"),
                Pages.Hint("typect (タイプ数カウンター) で数えた打鍵数を足します。typect の保存ファイル・CSV・テキストか、typect の一覧をコピーしたものを読みます。テキストは、1 行に「キー名, 回数」「日付, 回数」「合計, 回数」のどれかを書いた形です。"),
                Pages.Row(fromFile, fromClipboard)),
            Pages.Card(Pages.Heading("その他"), Pages.Row(lists, reset)),
            message);
    }

    private static IEnumerable<Control> Charts(KeyCounter counter)
    {
        var today = DateTime.Today;
        var days = Enumerable.Range(0, 14).Select(i => counter.OnDay(today.AddDays(i - 13))).ToArray();
        var keys = counter.TopKeys();
        var dayCounts = counter.RecentDays().ToDictionary(p => p.Key, p => p.Value);
        var analysis = counter.Analyze(today);
        yield return Pages.Card(Today(counter.Total, days));
        yield return Pages.Card(Section("キーボード", "よく打つキーほどピンクに近い色"), Keyboard(keys), Hands(analysis));
        yield return Pages.Card(Section("よく打つキー", "上位 10 キー"), Ranking(keys));
        yield return Pages.Card(Section("1 日のリズム", "時間帯ごとの打鍵数"), Rhythm(analysis));
        yield return Pages.Card(Section("日ごとの記録", "1 マス 1 日"), Calendar(dayCounts, today));
    }

    // 図の色。データの多さは水色からピンク (VISUAL_DESIGN.md の Sky・Pink) で、ライト / ダークで変えない
    private static readonly Color FewKeys = Color.Parse("#DDF1FC");
    private static readonly Color ManyKeys = Color.Parse("#FFB8D2");
    private static readonly Color MostKeys = Color.Parse("#FF6FA3");
    private static readonly Color RightHand = Color.Parse("#FF8AB4");
    private static readonly Color LightShadeInk = Color.Parse("#3A3348");
    private static readonly Color DayBar = Color.Parse("#1092D6");
    private static readonly Color TodayBar = Color.Parse("#DA4D84");

    /// <summary>
    /// 数の多さの色。0 は null (地の色 MeltEmpty)、少ないほど淡い水色で、多いキーはピンク (多いほど濃い)。
    /// 水色とピンクを混ぜると間がくすんだ紫になるので、混ぜずに途中で水色からピンクに切り替える。
    /// 平方根で伸ばす (よく打つキーの数は少ないキーの何十倍もあるので、そのままでは少ないキーがみな同じ淡さになる)。
    /// </summary>
    private static Color? Shade(long value, long max)
    {
        if (value <= 0 || max <= 0) return null;
        var t = Math.Sqrt((double)value / max);
        return t < 0.6 ? Mix(FewKeys, MeltypeTheme.Brand, t / 0.6) : Mix(ManyKeys, MostKeys, (t - 0.6) / 0.4);
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>色の付いた角の丸い四角。color が null なら地の色 (MeltEmpty)。</summary>
    private static Border Block(Color? color, double width, double height, double radius, string? tip = null, Control? child = null)
    {
        var block = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(radius), Child = child };
        if (color is { } c) block.Background = new SolidColorBrush(c);
        else Themed(block, Border.BackgroundProperty, "MeltEmpty");
        if (tip is not null)
        {
            ToolTip.SetTip(block, tip);
            ToolTip.SetShowDelay(block, 0);
        }
        return block;
    }

    /// <summary>Shade の地に載せる文字 (濃い地なら白、地の色なら MeltInk)。</summary>
    private static TextBlock OnShade(string text, Color? shade, double size)
    {
        var label = new TextBlock { Text = text, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (shade is { } c) label.Foreground = new SolidColorBrush(c.ToHsl().L < 0.62 ? Colors.White : LightShadeInk);
        else Themed(label, TextBlock.ForegroundProperty, "MeltInk");
        return label;
    }

    /// <summary>色をライト / ダークで変わるリソースから引く。</summary>
    private static T Themed<T>(T control, AvaloniaProperty property, string key) where T : Control
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }

    private static TextBlock Muted(string text, double size = 12) => Themed(new TextBlock { Text = text, FontSize = size }, TextBlock.ForegroundProperty, "MeltMuted");

    private static TextBlock Figure(string text, double size = 20) => new() { Text = text, FontSize = size, FontWeight = FontWeight.SemiBold };

    private static StackPanel Section(string title, string note) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 10,
        Children = { new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold }, WithMargin(Muted(note), new Thickness(0, 4, 0, 0)) },
    };

    private static T WithMargin<T>(T control, Thickness margin) where T : Control
    {
        control.Margin = margin;
        return control;
    }

    private static string N(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>今日の打鍵数を大きく、昨日との差と、14 日間の棒 (今日だけピンク)、累計。days は古い順の 14 日分 (最後が今日)。</summary>
    private static Grid Today(long total, long[] days)
    {
        var (today, yesterday) = (days[^1], days[^2]);
        var diff = today - yesterday;
        var change = Themed(new TextBlock { Text = $"{(diff >= 0 ? "▲" : "▼")} 昨日より {N(Math.Abs(diff))}", FontSize = 12 }, TextBlock.ForegroundProperty, diff >= 0 ? "MeltAccent" : "MeltMuted");
        var number = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children = { new TextBlock { Text = N(today), FontSize = 40, FontWeight = FontWeight.Light }, WithMargin(Muted("打", 14), new Thickness(0, 0, 0, 8)) },
        };
        number.Children[1].VerticalAlignment = VerticalAlignment.Bottom;
        var left = new StackPanel { Children = { Muted("今日", 14), number, change } };
        AutomationProperties.SetName(left, $"今日 {N(today)} 打、昨日 {N(yesterday)} 打、合計 {N(total)} 打");

        const double barsHeight = 44;
        var max = Math.Max(1, days.Max());
        var bars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Height = barsHeight };
        for (var i = 0; i < days.Length; i++)
        {
            var day = DateTime.Today.AddDays(i - days.Length + 1);
            // 棒は打鍵数の量そのものなので、白い地でもカードの暗い地でも 3:1 を超える濃さにする (淡い水色では、少ない日の短い棒が地に消える)
            Color? color = i == days.Length - 1 ? TodayBar : days[i] == 0 ? null : DayBar;
            var bar = Block(color, 8, Math.Max(3, barsHeight * days[i] / max), 2, $"{day:M/d (ddd)}  {N(days[i])} 打");
            bar.VerticalAlignment = VerticalAlignment.Bottom;
            bars.Children.Add(bar);
        }
        var right = new StackPanel
        {
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { WithMargin(Muted($"累計 {N(total)} 打"), new Thickness(0, 0, 0, 8)), bars, Muted("14 日間") },
        };
        right.Children[0].HorizontalAlignment = HorizontalAlignment.Right;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { left, right } };
        Grid.SetColumn(right, 1);
        return grid;
    }

    // キーボードの図: JIS 配列。1 行に (仮想キーコード, 表示, 幅) を並べる。幅の単位は 1 キーの幅、仮想キーコードが 0 なら隙間。
    // 数は KeyCounter.KeyName(仮想キーコード) の名前で引く (数えるときと同じ名前になる)
    private static readonly (int Vk, string Label, double Width)[][] Rows =
    [
        [(0x1B, "Esc", 1), (0, "", 0.5), (0x70, "F1", 1), (0x71, "F2", 1), (0x72, "F3", 1), (0x73, "F4", 1), (0, "", 0.25),
            (0x74, "F5", 1), (0x75, "F6", 1), (0x76, "F7", 1), (0x77, "F8", 1), (0, "", 0.25),
            (0x78, "F9", 1), (0x79, "F10", 1), (0x7A, "F11", 1), (0x7B, "F12", 1)],
        [(VirtualKeys.Kanji, "半/全", 1), (0x31, "1", 1), (0x32, "2", 1), (0x33, "3", 1), (0x34, "4", 1), (0x35, "5", 1), (0x36, "6", 1), (0x37, "7", 1),
            (0x38, "8", 1), (0x39, "9", 1), (0x30, "0", 1), (VirtualKeys.OemMinus, "-", 1), (0xDE, "^", 1), (0xDC, "¥", 1), (VirtualKeys.Back, "BS", 1),
            (0, "", 0.25), (0x2E, "Del", 1)],
        [(VirtualKeys.Tab, "Tab", 1.5), (0x51, "Q", 1), (0x57, "W", 1), (0x45, "E", 1), (0x52, "R", 1), (0x54, "T", 1), (0x59, "Y", 1), (0x55, "U", 1),
            (0x49, "I", 1), (0x4F, "O", 1), (0x50, "P", 1), (0xC0, "@", 1), (VirtualKeys.Oem4, "[", 1), (VirtualKeys.Return, "", 1.5)],
        [(0x14, "英数", 1.75), (0x41, "A", 1), (0x53, "S", 1), (0x44, "D", 1), (0x46, "F", 1), (0x47, "G", 1), (0x48, "H", 1), (0x4A, "J", 1),
            (0x4B, "K", 1), (0x4C, "L", 1), (0xBB, ";", 1), (0xBA, ":", 1), (VirtualKeys.Oem6, "]", 1), (VirtualKeys.Return, "Enter", 1.25)],
        [(VirtualKeys.LShift, "Shift", 2.25), (0x5A, "Z", 1), (0x58, "X", 1), (0x43, "C", 1), (0x56, "V", 1), (0x42, "B", 1), (0x4E, "N", 1), (0x4D, "M", 1),
            (VirtualKeys.OemComma, ",", 1), (VirtualKeys.OemPeriod, ".", 1), (VirtualKeys.Oem2, "/", 1), (0xE2, "_", 1), (VirtualKeys.RShift, "Shift", 1.75),
            (0, "", 1.25), (VirtualKeys.Up, "↑", 1)],
        [(VirtualKeys.LControl, "Ctrl", 1.5), (VirtualKeys.LWin, "Win", 1.25), (VirtualKeys.LMenu, "Alt", 1.25), (VirtualKeys.NonConvert, "無変換", 1.25),
            (VirtualKeys.Space, "", 4.5), (VirtualKeys.Convert, "変換", 1.25), (VirtualKeys.Kana, "かな", 1.25), (VirtualKeys.RMenu, "Alt", 1.25),
            (VirtualKeys.RControl, "Ctrl", 1.5), (0, "", 0.25), (VirtualKeys.Left, "←", 1), (VirtualKeys.Down, "↓", 1), (VirtualKeys.Right, "→", 1)],
    ];

    /// <summary>
    /// 2 つのキーをまとめて数える名前に付ける注記。左右のある修飾キーと、¥ と _ のキー (KeyName が同じ名前にする) は、
    /// 図では 2 つのキーが同じ色になるので、ツールチップでそう書く。
    /// </summary>
    private static string Merged(int vk) => KeyCounter.KeyName(vk) switch
    {
        "Shift" or "Ctrl" or "Alt" or "Win" => " (左右の合計)",
        "\\" => " (¥ と _ の合計)",
        _ => "",
    };

    /// <summary>キーボードの図 (よく打つキーほど濃い)。狭い窓では全体を縮める。</summary>
    private static Viewbox Keyboard(List<KeyValuePair<string, long>> top)
    {
        const double unit = 38;
        const double height = unit * 0.92;
        const double gap = unit * 0.1;
        var keys = top.ToDictionary(p => p.Key, p => p.Value);
        var total = Math.Max(1, keys.Values.Sum());
        var max = keys.Count == 0 ? 0 : keys.Values.Max();
        var canvas = new Canvas();
        var y = 0.0;
        for (var row = 0; row < Rows.Length; row++)
        {
            // ファンクションキーの段は低くし、下を少し空ける
            var rowHeight = row == 0 ? height * 0.72 : height;
            var x = 0.0;
            foreach (var (vk, label, w) in Rows[row])
            {
                var (left, top_, width, keyHeight) = (x + gap / 2, y + gap / 2, unit * w - gap, rowHeight - gap);
                x += unit * w;
                if (vk == 0) continue;
                // Enter は 2 段にまたがる (上の段の幅 1.5・下の段の幅 1.25 で、右をそろえる)。下の段は上へのばして、上の段との隙間を埋め、名前を書く
                if (vk == VirtualKeys.Return && row == 3) (top_, keyHeight) = (top_ - gap - rowHeight * 0.5, keyHeight + gap + rowHeight * 0.5);
                var name = KeyCounter.KeyName(vk);
                var count = keys.GetValueOrDefault(name);
                var shade = Shade(count, max);
                // 入らなければ小さい文字にする (半/全・無変換など)
                var key = Block(shade, width, keyHeight, unit * 0.14, $"{name}{Merged(vk)}  {N(count)} 打 ({100.0 * count / total:0.0}%)",
                    label.Length == 0 ? null : OnShade(label, shade, label.Length <= 2 ? 13 : 10));
                Canvas.SetLeft(key, left);
                Canvas.SetTop(key, top_);
                canvas.Children.Add(key);
            }
            y += rowHeight + (row == 0 ? gap * 2.5 : 0);
        }
        // 右の矢印キーまで入れた幅 (キーの数)
        canvas.Width = unit * 18.25;
        canvas.Height = y;
        return new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Child = canvas };
    }

    /// <summary>左手 / 右手の帯と、打ち直し・スペース・修飾キーの割合。</summary>
    private static StackPanel Hands(KeyCounter.Analysis a)
    {
        var left = a.LeftHandShare;
        var right = left == 0 ? 0 : 1 - left;
        var bar = new Grid { Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0) };
        if (left + right == 0) bar.Children.Add(Themed(new Border { CornerRadius = new CornerRadius(4) }, Border.BackgroundProperty, "MeltEmpty"));
        else
        {
            bar.ColumnDefinitions = new ColumnDefinitions($"{left.ToString(CultureInfo.InvariantCulture)}*,{right.ToString(CultureInfo.InvariantCulture)}*");
            var leftBar = new Border { Background = new SolidColorBrush(MeltypeTheme.Brand), CornerRadius = new CornerRadius(4, 0, 0, 4) };
            var rightBar = new Border { Background = new SolidColorBrush(RightHand), CornerRadius = new CornerRadius(0, 4, 4, 0) };
            Grid.SetColumn(rightBar, 1);
            bar.Children.Add(leftBar);
            bar.Children.Add(rightBar);
        }
        ToolTip.SetTip(bar, "英字・数字・記号のキーを、タッチタイピングで打つ手で分けた割合");
        var hands = new DockPanel();
        var leftText = Themed(new TextBlock { Text = $"左手 {left:P0}", FontWeight = FontWeight.SemiBold }, TextBlock.ForegroundProperty, "MeltLeftHandInk");
        var rightText = Themed(new TextBlock { Text = $"右手 {right:P0}", FontWeight = FontWeight.SemiBold }, TextBlock.ForegroundProperty, "MeltRightHandInk");
        DockPanel.SetDock(leftText, Dock.Left);
        DockPanel.SetDock(rightText, Dock.Right);
        hands.Children.AddRange([leftText, rightText, bar]);
        return new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0),
            Children = { hands, Muted($"打ち直し (BackSpace・Delete) {a.CorrectionShare:P1}　　スペース {a.SpaceShare:P1}　　修飾キー {a.ModifierShare:P1}") },
        };
    }

    /// <summary>よく打つキーの順位。</summary>
    private static Control Ranking(List<KeyValuePair<string, long>> keys)
    {
        if (keys.Count == 0) return Muted("まだ数えていません。", 14);
        var total = Math.Max(1, keys.Sum(p => p.Value));
        var max = keys[0].Value;
        var rows = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 10, RowSpacing = 6 };
        foreach (var (i, (key, count)) in keys.Take(10).Index())
        {
            rows.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var shade = Shade(count, max);
            var bar = new Grid { Height = 8, ColumnDefinitions = new ColumnDefinitions($"{count.ToString(CultureInfo.InvariantCulture)}*,{(max - count).ToString(CultureInfo.InvariantCulture)}*") };
            bar.Children.Add(Block(shade, double.NaN, 8, 4));
            var rest = Block(null, double.NaN, 8, 4);
            Grid.SetColumn(rest, 1);
            bar.Children.Add(rest);
            Control[] cells =
            [
                Muted((i + 1).ToString(CultureInfo.InvariantCulture), 14),
                Block(shade, 76, 24, 6, child: OnShade(key, shade, 12)),
                bar,
                new TextBlock { Text = N(count), HorizontalAlignment = HorizontalAlignment.Right },
            ];
            foreach (var (column, cell) in cells.Index())
            {
                cell.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(cell, i);
                Grid.SetColumn(cell, column);
                ToolTip.SetTip(cell, $"{key}  {N(count)} 打 ({100.0 * count / total:0.0}%)");
                rows.Children.Add(cell);
            }
        }
        return rows;
    }

    /// <summary>
    /// 24 時間の輪: 時計のように真上を 0 時にして、時間帯ごとの数を外へ伸びる花びらで描く。色はキーボードの図と同じく、多いほどピンクに近づく。
    /// 右に、日ごとの数 (1 日の平均・最多の日・連続日数・この 7 日間)。
    /// </summary>
    private static WrapPanel Rhythm(KeyCounter.Analysis a)
    {
        const double size = 220;
        const double outer = size / 2 - 16;
        const double inner = outer * 0.38;
        const double center = size / 2;
        var petal = 2 * Math.PI * inner / 24 * 0.62;
        var max = Math.Max(1, a.Hours.Max());
        var canvas = new Canvas { Width = size, Height = size };
        foreach (var (radius, dashed) in new[] { (inner, false), (outer, true) })
        {
            var ring = Themed(new Ellipse { Width = radius * 2, Height = radius * 2, StrokeThickness = 1, StrokeDashArray = dashed ? [2, 3] : null }, Shape.StrokeProperty, "MeltEmpty");
            Canvas.SetLeft(ring, center - radius);
            Canvas.SetTop(ring, center - radius);
            canvas.Children.Add(ring);
        }
        for (var h = 0; h < 24; h++)
        {
            var angle = (h + 0.5) / 24 * 2 * Math.PI - Math.PI / 2;
            var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
            var length = (outer - inner - petal) * a.Hours[h] / max;
            var from = new Point(center + cos * (inner + petal / 2), center + sin * (inner + petal / 2));
            var line = new Line { StartPoint = from, EndPoint = new Point(from.X + cos * length, from.Y + sin * length), StrokeThickness = petal, StrokeLineCap = PenLineCap.Round };
            if (Shade(a.Hours[h], max) is { } shade) line.Stroke = new SolidColorBrush(shade);
            else Themed(line, Shape.StrokeProperty, "MeltEmpty");
            ToolTip.SetTip(line, $"{h} 時台  {N(a.Hours[h])} 打");
            ToolTip.SetShowDelay(line, 0);
            canvas.Children.Add(line);
        }
        foreach (var h in new[] { 0, 6, 12, 18 })
        {
            var angle = h / 24.0 * 2 * Math.PI - Math.PI / 2;
            var label = new Border { Width = 24, Height = 16, Child = Muted(h.ToString(CultureInfo.InvariantCulture)) };
            ((TextBlock)label.Child).HorizontalAlignment = HorizontalAlignment.Center;
            Canvas.SetLeft(label, center + Math.Cos(angle) * (outer + 9) - 12);
            Canvas.SetTop(label, center + Math.Sin(angle) * (outer + 9) - 8);
            canvas.Children.Add(label);
        }
        if (a.PeakHour >= 0)
        {
            var peak = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { Figure(a.PeakHour.ToString(CultureInfo.InvariantCulture)), WithMargin(Muted("時台"), new Thickness(0, 0, 0, 4)) },
            };
            peak.Children[1].VerticalAlignment = VerticalAlignment.Bottom;
            // 輪の真ん中に置く (Canvas は子を左上に置くので、輪と同じ大きさの Grid で中央にそろえる)
            canvas.Children.Add(new Grid { Width = size, Height = size, Children = { peak } });
        }

        (string Label, string Value, string Note)[] facts =
        [
            ("1 日の平均", $"{N(a.DailyAverage)} 打", $"{a.ActiveDays} 日分"),
            ("この 7 日間", $"{N(a.Last7Days)} 打", Change(a.Last7Days, a.Previous7Days)),
            ("連続日数", $"{a.Streak} 日", ""),
            ("最多の日", a.BestDay is null ? "-" : $"{N(a.BestDayCount)} 打", a.BestDay ?? ""),
        ];
        var numbers = new StackPanel { Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (label, value, note) in facts)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Figure(value), WithMargin(Muted(note), new Thickness(0, 0, 0, 4)) } };
            line.Children[1].VerticalAlignment = VerticalAlignment.Bottom;
            numbers.Children.Add(new StackPanel { Children = { Muted(label), line } });
        }
        return new WrapPanel { ItemSpacing = 24, Children = { canvas, numbers } };
    }

    private static string Change(long now, long before) =>
        before == 0 ? "" : $"前の 7 日間から {(now - before) * 100.0 / before:+0;-0;±0}%";

    /// <summary>日ごとの記録: 1 列が 1 週間 (上が月曜)、右の端が今週。狭い窓では全体を縮める。</summary>
    private static StackPanel Calendar(Dictionary<string, long> days, DateTime today)
    {
        const int weeks = 44;
        const double cell = 13;
        const double gap = 3;
        const double labelWidth = 22;
        const double top = 18;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var start = monday.AddDays(-7 * (weeks - 1));
        var max = Math.Max(1, days.Values.DefaultIfEmpty(0).Max());
        var canvas = new Canvas { Width = labelWidth + weeks * (cell + gap), Height = top + 7 * (cell + gap) };
        void Place(Control control, double x, double y)
        {
            Canvas.SetLeft(control, x);
            Canvas.SetTop(control, y);
            canvas.Children.Add(control);
        }
        foreach (var (row, label) in new[] { (0, "月"), (2, "水"), (4, "金") })
            Place(Muted(label, 10), 0, top + row * (cell + gap));
        for (var w = 0; w < weeks; w++)
        {
            var left = labelWidth + w * (cell + gap);
            var weekStart = start.AddDays(7 * w);
            // 月の名前は、その月に入った週の上に置く。左の端の週は、次の週で月が変わるなら置かない (名前が重なる)
            var month = weekStart.Month;
            if (w == 0 ? weekStart.AddDays(7).Month == month : weekStart.AddDays(-7).Month != month)
                Place(Muted($"{month}月", 10), left, 0);
            for (var d = 0; d < 7; d++)
            {
                var day = weekStart.AddDays(d);
                if (day > today) break;
                var count = days.GetValueOrDefault(KeyCounter.DayKey(day));
                var block = Block(Shade(count, max), cell, cell, 3, $"{day:yyyy/M/d (ddd)}  {N(count)} 打");
                if (day == today)
                {
                    block.BorderThickness = new Thickness(1.5);
                    Themed(block, Border.BorderBrushProperty, "MeltInk");
                }
                Place(block, left, top + d * (cell + gap));
            }
        }

        // 色の見本
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Spacing = gap, HorizontalAlignment = HorizontalAlignment.Right, Children = { WithMargin(Muted("少ない"), new Thickness(0, 0, 4, 0)) } };
        foreach (var t in new[] { 0, 0.05, 0.2, 0.5, 1.0 })
            legend.Children.Add(Block(Shade((long)(t * 1000), 1000), cell, cell, 3));
        legend.Children.Add(WithMargin(Muted("多い"), new Thickness(4, 0, 0, 0)));
        foreach (var child in legend.Children) child.VerticalAlignment = VerticalAlignment.Center;
        return new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Left,
            Children = { new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = canvas }, legend },
        };
    }

    /// <summary>キーごと・日ごとの全部の一覧 (開いたときの数)。</summary>
    private static TabControl Lists(KeyCounter counter)
    {
        var keys = counter.TopKeys();
        var total = Math.Max(1, keys.Sum(p => p.Value));
        var keyLines = keys.Select(p => $"{p.Key}\t{N(p.Value)}\t{100.0 * p.Value / total:0.0}%");
        var dayLines = counter.RecentDays().Select(p => $"{p.Key}\t{N(p.Value)}");
        static SelectableTextBlock Table(IEnumerable<string> lines) => new() { Text = string.Join('\n', lines), FontFamily = "monospace" };
        return new TabControl
        {
            Margin = new Thickness(20, 12),
            ItemsSource = new[]
            {
                new TabItem { Header = "キーごと", Content = Table(keyLines) },
                new TabItem { Header = "日ごと", Content = Table(dayLines) },
            },
        };
    }
}
