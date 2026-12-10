// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using Meltype.Config;
using Meltype.Input;

namespace Meltype.UI;

/// <summary>
/// 打鍵数 (設定アプリの「打鍵数」)。typect (タイプ数カウンター) のように、合計・今日・キーごと・日ごとの打鍵数を見せる。
/// 上の帯に今日と合計、その下で「分析 (カードとグラフ) / キーごと / 日ごと」を切り替える。
/// typect で数えた分は「typect から引き継ぐ…」で足せる (一覧をコピーしたテキスト・CSV)。
/// </summary>
internal sealed class KeyCountForm : Form
{
    private readonly KeyCounter _counter;
    private readonly SummaryHeader _summary = new();
    private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly DataGridView _keyGrid = Grid();
    private readonly DataGridView _dayGrid = Grid();
    private readonly AnalysisView _analysis = new();
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 1000 };

    public KeyCountForm(MeltypeEngine engine)
    {
        _counter = engine.KeyCounter;
        Text = "Meltype 打鍵数";
        StartPosition = FormStartPosition.CenterScreen;
        Font = MeltypeLook.Font(9.5F);
        BackColor = MeltypeLook.Background;
        ForeColor = MeltypeLook.Ink;
        Icon = MeltypeLook.Logo(32);
        Size = new Size(LogicalToDeviceUnits(600), LogicalToDeviceUnits(700));
        // 幅の下限は、切り替えのボタンと「数え方」が 1 行に並ぶ幅
        MinimumSize = new Size(LogicalToDeviceUnits(560), LogicalToDeviceUnits(460));

        _keyGrid.Columns.Add("key", "キー");
        _keyGrid.Columns.Add("count", "回数");
        _keyGrid.Columns.Add("share", "割合");
        _dayGrid.Columns.Add("day", "日");
        _dayGrid.Columns.Add("count", "回数");
        foreach (var grid in new[] { _keyGrid, _dayGrid })
            for (var i = 1; i < grid.Columns.Count; i++) grid.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;

        // 分析は縦に長いので、窓が低いときはスクロールする
        var analysisPage = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        _analysis.Dock = DockStyle.Top;
        analysisPage.Controls.Add(_analysis);
        var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(LogicalToDeviceUnits(16), LogicalToDeviceUnits(4), LogicalToDeviceUnits(16), LogicalToDeviceUnits(4)) };
        (string Name, Control Page)[] pages = [("分析", analysisPage), ("キーごと", _keyGrid), ("日ごと", _dayGrid)];
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };
        foreach (var (name, page) in pages)
        {
            page.Visible = page == analysisPage;
            content.Controls.Add(page);
            var tab = new MeltypeLook.RoundButton(name, primary: page == analysisPage) { MinimumSize = new Size(LogicalToDeviceUnits(84), 0) };
            tab.Click += (_, _) =>
            {
                foreach (var (_, other) in pages) other.Visible = other == page;
                foreach (var button in tabs.Controls.OfType<MeltypeLook.RoundButton>()) button.Primary = button == tab;
            };
            tabs.Controls.Add(tab);
        }

        var import = new MeltypeLook.RoundButton("typect から引き継ぐ…");
        import.Click += (_, _) => Import();
        var reset = new MeltypeLook.RoundButton("リセット…");
        reset.Click += (_, _) => Reset();
        var close = new MeltypeLook.RoundButton("閉じる", primary: true) { DialogResult = DialogResult.Cancel, MinimumSize = new Size(LogicalToDeviceUnits(88), 0) };
        close.Click += (_, _) => Close();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        buttons.Controls.AddRange([close, reset, import]);
        // 数え方は、切り替えのボタンの右に置く (下のボタンと並べると、狭い窓で重なる)
        _mode.Width = LogicalToDeviceUnits(170);
        _mode.Margin = new Padding(0, LogicalToDeviceUnits(7), LogicalToDeviceUnits(4), 0);
        var modeRow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
        modeRow.Controls.Add(new Label { Text = "数え方", AutoSize = true, ForeColor = MeltypeLook.Muted, Margin = new Padding(0, LogicalToDeviceUnits(10), LogicalToDeviceUnits(6), 0) });
        modeRow.Controls.Add(_mode);
        var toolbar = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(54), Padding = new Padding(LogicalToDeviceUnits(12), LogicalToDeviceUnits(10), LogicalToDeviceUnits(12), LogicalToDeviceUnits(4)) };
        toolbar.Controls.Add(tabs);
        toolbar.Controls.Add(modeRow);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = LogicalToDeviceUnits(52), Padding = new Padding(LogicalToDeviceUnits(16), LogicalToDeviceUnits(6), LogicalToDeviceUnits(12), LogicalToDeviceUnits(8)) };
        footer.Controls.Add(buttons);

        Controls.Add(content);
        Controls.Add(toolbar);
        Controls.Add(_summary);
        Controls.Add(footer);
        CancelButton = close;

        var modes = Enum.GetValues<KeyCountMode>();
        _mode.Items.AddRange([.. modes.Select(mode => SettingsCatalog.ChoiceName(typeof(KeyCountMode), mode))]);
        void ShowMode() => _mode.SelectedIndex = Array.IndexOf(modes, engine.Running.KeyCount);
        ShowMode();
        // 設定アプリで変えた値を出すときに書き戻さないよう、利用者が選んだときだけ受け取る
        _mode.SelectionChangeCommitted += (_, _) => engine.EditSettings(settings => settings.KeyCount = modes[_mode.SelectedIndex]);

        // 開いたままでも、分析・キーごと・日ごとを今の数にする (数が変わったときだけ作り直す)
        _refresh.Tick += (_, _) =>
        {
            if (!_mode.DroppedDown) ShowMode();
            if (_counter.Total != _shownTotal) Reload();
            else UpdateSummary();
        };
        _refresh.Start();
        FormClosed += (_, _) => _refresh.Dispose();
        Reload();
    }

    /// <summary>読み取り専用の一覧を、線の少ない淡い色にする (行は 1 行おきに薄い水色)。</summary>
    private static DataGridView Grid()
    {
        var grid = FormControls.ReadOnlyGrid();
        grid.BackgroundColor = Color.White;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.GridColor = MeltypeLook.Line;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.ColumnHeadersDefaultCellStyle.BackColor = MeltypeLook.SkySoft;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = MeltypeLook.SkyDeep;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = MeltypeLook.SkySoft;
        grid.ColumnHeadersDefaultCellStyle.Font = MeltypeLook.Font(9.5F, FontStyle.Bold);
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 4, 6, 4);
        grid.DefaultCellStyle.ForeColor = MeltypeLook.Ink;
        grid.DefaultCellStyle.SelectionBackColor = MeltypeLook.PinkSoft;
        grid.DefaultCellStyle.SelectionForeColor = MeltypeLook.Ink;
        grid.DefaultCellStyle.Padding = new Padding(6, 2, 6, 2);
        grid.AlternatingRowsDefaultCellStyle.BackColor = MeltypeLook.Background;
        return grid;
    }

    private void UpdateSummary() => _summary.Show(_counter.OnDay(DateTime.Today), _counter.Total);

    private long _shownTotal = -1;

    private void Reload()
    {
        _shownTotal = _counter.Total;
        UpdateSummary();
        var total = Math.Max(1, _counter.TopKeys().Sum(p => p.Value));
        _keyGrid.Rows.Clear();
        foreach (var (key, count) in _counter.TopKeys())
            _keyGrid.Rows.Add(key, count.ToString("N0", CultureInfo.CurrentCulture), $"{100.0 * count / total:0.0}%");
        _dayGrid.Rows.Clear();
        foreach (var (day, count) in _counter.RecentDays())
            _dayGrid.Rows.Add(day, count.ToString("N0", CultureInfo.CurrentCulture));
        _analysis.Show(_counter.Analyze(DateTime.Today));
    }

    private static string Change(long now, long before) =>
        before == 0 ? "" : $"前の 7 日間から {(now - before) * 100.0 / before:+0;-0;±0}%";

    /// <summary>上の帯: 今日と合計の打鍵数を大きく出す。</summary>
    private sealed class SummaryHeader : Control
    {
        private long _today;
        private long _total;
        private readonly Font _label = MeltypeLook.Font(9.5F);
        private readonly Font _number = MeltypeLook.Font(22F, FontStyle.Bold);
        private readonly Font _unit = MeltypeLook.Font(10F);

        public SummaryHeader()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Dock = DockStyle.Top;
        }

        public void Show(long today, long total)
        {
            if (today == _today && total == _total && IsHandleCreated) return;
            (_today, _total) = (today, total);
            Text = $"今日 {today:N0} 打、合計 {total:N0} 打";
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Height = LogicalToDeviceUnits(104);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            MeltypeLook.Smooth(g);
            using (var gradient = new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle, MeltypeLook.SkySoft, MeltypeLook.PinkSoft, System.Drawing.Drawing2D.LinearGradientMode.Horizontal))
            {
                gradient.InterpolationColors = new System.Drawing.Drawing2D.ColorBlend { Colors = [MeltypeLook.SkySoft, MeltypeLook.PeriSoft, MeltypeLook.PinkSoft], Positions = [0F, 0.55F, 1F] };
                g.FillRectangle(gradient, ClientRectangle);
            }
            var logoSize = LogicalToDeviceUnits(44);
            var left = LogicalToDeviceUnits(20);
            using (var logo = MeltypeLook.Logo(logoSize))
                g.DrawIcon(logo, new Rectangle(left, (Height - logoSize) / 2, logoSize, logoSize));
            var x = left + logoSize + LogicalToDeviceUnits(20);
            x = Figure(g, x, "今日", _today, MeltypeLook.SkyDeep) + LogicalToDeviceUnits(36);
            Figure(g, x, "合計", _total, MeltypeLook.PinkDeep);
        }

        /// <summary>見出しと数を 1 組描き、右の端を返す。</summary>
        private int Figure(Graphics g, int x, string label, long value, Color color)
        {
            var number = value.ToString("N0", CultureInfo.CurrentCulture);
            var labelSize = TextRenderer.MeasureText(g, label, _label);
            var numberSize = TextRenderer.MeasureText(g, number, _number);
            var unitSize = TextRenderer.MeasureText(g, "打", _unit);
            var top = (Height - labelSize.Height - numberSize.Height) / 2;
            TextRenderer.DrawText(g, label, _label, new Point(x, top), MeltypeLook.Muted);
            TextRenderer.DrawText(g, number, _number, new Point(x, top + labelSize.Height), color);
            TextRenderer.DrawText(g, "打", _unit, new Point(x + numberSize.Width - LogicalToDeviceUnits(4), top + labelSize.Height + numberSize.Height - unitSize.Height - LogicalToDeviceUnits(5)), MeltypeLook.Muted);
            return x + numberSize.Width + unitSize.Width;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _label.Dispose();
                _number.Dispose();
                _unit.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 分析: 数のカード (打った日数・1 日の平均など)、時間帯ごとの棒グラフ、キーの使い方の割合のバー。
    /// 高さは中身から決める (外のパネルがスクロールする)。読み上げ用に、同じ内容を Text に持つ。
    /// </summary>
    private sealed class AnalysisView : Control
    {
        private KeyCounter.Analysis? _analysis;
        private readonly Font _heading = MeltypeLook.Font(10.5F, FontStyle.Bold);
        private readonly Font _label = MeltypeLook.Font(8.5F);
        private readonly Font _value = MeltypeLook.Font(13F, FontStyle.Bold);
        private readonly Font _small = MeltypeLook.Font(8F);

        public AnalysisView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = MeltypeLook.Background;
        }

        public void Show(KeyCounter.Analysis analysis)
        {
            _analysis = analysis;
            Text = Describe(analysis);
            Height = Draw(null);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            MeltypeLook.Smooth(e.Graphics);
            Draw(e.Graphics);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Invalidate();
        }

        private int U(float logical) => LogicalToDeviceUnits((int)Math.Round(logical));

        /// <summary>g があれば描き、描いたときの高さを返す (g が null なら高さだけ)。</summary>
        private int Draw(Graphics? g)
        {
            if (_analysis is not { } a) return 0;
            var width = Math.Max(U(200), Width);
            var y = U(4);

            y = Heading(g, "ようす", y);
            (string Label, string Value, string Note, Color Color)[] tiles =
            [
                ("打った日数", $"{a.ActiveDays:N0} 日", "", MeltypeLook.SkyDeep),
                ("1 日の平均", $"{a.DailyAverage:N0} 打", "", MeltypeLook.SkyDeep),
                ("続けて打った日数", $"{a.Streak:N0} 日", "", MeltypeLook.PinkDeep),
                ("いちばん打った日", a.BestDay ?? "-", a.BestDay is null ? "" : $"{a.BestDayCount:N0} 打", MeltypeLook.Ink),
                ("この 7 日間", $"{a.Last7Days:N0} 打", Change(a.Last7Days, a.Previous7Days), MeltypeLook.Ink),
                ("よく打つ時間帯", a.PeakHour < 0 ? "-" : $"{a.PeakHour} 時台", "", MeltypeLook.Ink),
            ];
            const int columns = 3;
            var gap = U(10);
            var tileWidth = (width - gap * (columns - 1)) / (float)columns;
            var tileHeight = U(76);
            for (var i = 0; i < tiles.Length; i++)
            {
                var x = i % columns * (tileWidth + gap);
                var top = y + i / columns * (tileHeight + gap);
                if (g is null) continue;
                var bounds = new RectangleF(x, top, tileWidth - 1, tileHeight - 1);
                MeltypeLook.Card(g, bounds, U(12));
                var (label, value, note, color) = tiles[i];
                var inner = Rectangle.Round(new RectangleF(x + U(12), top + U(8), tileWidth - U(24), tileHeight - U(16)));
                TextRenderer.DrawText(g, label, _label, inner, MeltypeLook.Muted, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
                var labelHeight = TextRenderer.MeasureText(g, label, _label).Height;
                var valueRect = new Rectangle(inner.X, inner.Y + labelHeight, inner.Width, inner.Height - labelHeight);
                TextRenderer.DrawText(g, value, _value, valueRect, color, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
                if (note.Length > 0)
                    TextRenderer.DrawText(g, note, _small, inner, MeltypeLook.Muted, TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis);
            }
            y += (tiles.Length + columns - 1) / columns * (tileHeight + gap) + U(6);

            y = Heading(g, "時間帯ごと", y);
            var chartHeight = U(150);
            if (g is not null) Hours(g, new RectangleF(0, y, width - 1, chartHeight), a);
            y += chartHeight + U(16);

            y = Heading(g, "キーの使い方", y);
            var right = a.LeftHandShare == 0 ? 0 : 1 - a.LeftHandShare;
            y = Meter(g, y, width, "左手 / 右手", a.LeftHandShare, $"{a.LeftHandShare:P0} / {right:P0}", split: true);
            y = Meter(g, y, width, "打ち直し (BackSpace・Delete)", a.CorrectionShare, $"{a.CorrectionShare:P1}");
            y = Meter(g, y, width, "スペース", a.SpaceShare, $"{a.SpaceShare:P1}");
            y = Meter(g, y, width, "修飾キー (Shift・Ctrl・Alt・Win)", a.ModifierShare, $"{a.ModifierShare:P1}");
            return y + U(8);
        }

        private int Heading(Graphics? g, string text, int y)
        {
            if (g is not null)
            {
                // 見出しの頭に、ロゴの色の小さな丸
                using var dot = new SolidBrush(MeltypeLook.Pink);
                var size = U(8);
                var height = TextRenderer.MeasureText(g, text, _heading).Height;
                g.FillEllipse(dot, 0, y + (height - size) / 2F, size, size);
                TextRenderer.DrawText(g, text, _heading, new Point(size + U(6), y), MeltypeLook.Ink);
            }
            return y + U(28);
        }

        /// <summary>24 時間の棒グラフ。いちばん多い時間帯はピンク、ほかは水色。目盛りの数字は 3 時間ごと。</summary>
        private void Hours(Graphics g, RectangleF bounds, KeyCounter.Analysis a)
        {
            MeltypeLook.Card(g, bounds, U(12));
            var inner = RectangleF.Inflate(bounds, -U(12), -U(10));
            var labelHeight = TextRenderer.MeasureText(g, "0", _small).Height;
            var plot = inner with { Height = inner.Height - labelHeight - U(4) };
            var max = Math.Max(1, a.Hours.Max());
            var slot = plot.Width / 24F;
            var barWidth = Math.Max(2F, slot * 0.62F);
            using var sky = new SolidBrush(MeltypeLook.Sky);
            using var pink = new SolidBrush(MeltypeLook.Pink);
            using var track = new SolidBrush(MeltypeLook.SkySoft);
            for (var h = 0; h < 24; h++)
            {
                var x = plot.X + h * slot + (slot - barWidth) / 2;
                using (var empty = MeltypeLook.Rounded(new RectangleF(x, plot.Y, barWidth, plot.Height), barWidth / 2))
                    g.FillPath(track, empty);
                var height = plot.Height * a.Hours[h] / max;
                if (height > 0)
                {
                    using var bar = MeltypeLook.Rounded(new RectangleF(x, plot.Bottom - Math.Max(height, barWidth), barWidth, Math.Max(height, barWidth)), barWidth / 2);
                    g.FillPath(h == a.PeakHour ? pink : sky, bar);
                }
                if (h % 3 == 0)
                    TextRenderer.DrawText(g, h.ToString(CultureInfo.InvariantCulture), _small,
                        Rectangle.Round(new RectangleF(plot.X + h * slot - slot, plot.Bottom + U(4), slot * 3, labelHeight)), MeltypeLook.Muted, TextFormatFlags.HorizontalCenter);
            }
        }

        /// <summary>割合のバー。split なら左を水色・右をピンクで塗り分ける (左手 / 右手)。</summary>
        private int Meter(Graphics? g, int y, int width, string label, double share, string value, bool split = false)
        {
            var rowHeight = U(34);
            if (g is null) return y + rowHeight;
            var labelWidth = Math.Min(U(230), width * 0.45F);
            var valueWidth = U(92);
            TextRenderer.DrawText(g, label, _label, Rectangle.Round(new RectangleF(0, y, labelWidth, rowHeight - U(10))), MeltypeLook.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, value, _label, Rectangle.Round(new RectangleF(width - valueWidth, y, valueWidth, rowHeight - U(10))), MeltypeLook.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            var barHeight = U(10);
            var bar = new RectangleF(labelWidth + U(8), y + (rowHeight - U(10) - barHeight) / 2F, Math.Max(U(20), width - labelWidth - valueWidth - U(16)), barHeight);
            using (var trackPath = MeltypeLook.Rounded(bar, barHeight / 2F))
            using (var track = new SolidBrush(split ? MeltypeLook.Pink : MeltypeLook.SkySoft))
                g.FillPath(track, trackPath);
            var filled = (float)(bar.Width * Math.Clamp(share, 0, 1));
            if (filled > 0)
            {
                using var fillPath = MeltypeLook.Rounded(bar with { Width = Math.Max(filled, barHeight) }, barHeight / 2F);
                using var fill = new SolidBrush(MeltypeLook.Sky);
                g.FillPath(fill, fillPath);
            }
            return y + rowHeight;
        }

        private static string Describe(KeyCounter.Analysis a) => string.Join("\r\n",
            $"打った日数 {a.ActiveDays:N0} 日",
            $"1 日の平均 {a.DailyAverage:N0} 打",
            $"いちばん打った日 {(a.BestDay is null ? "-" : $"{a.BestDay} ({a.BestDayCount:N0} 打)")}",
            $"続けて打った日数 {a.Streak:N0} 日",
            $"この 7 日間 {a.Last7Days:N0} 打 (その前の 7 日間 {a.Previous7Days:N0} 打)",
            $"よく打つ時間帯 {(a.PeakHour < 0 ? "-" : $"{a.PeakHour} 時台")}",
            $"左手 / 右手 {a.LeftHandShare:P0} / {(a.LeftHandShare == 0 ? 0 : 1 - a.LeftHandShare):P0}",
            $"打ち直し {a.CorrectionShare:P1}",
            $"スペース {a.SpaceShare:P1}",
            $"修飾キー {a.ModifierShare:P1}");

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _heading.Dispose();
                _label.Dispose();
                _value.Dispose();
                _small.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    private void Import()
    {
        var choice = MessageBox.Show(this,
            "typect (タイプ数カウンター) で数えた打鍵数を、Meltype の打鍵数に足します。\n\n" +
            "「はい」: ファイル (typect の保存ファイル・CSV・テキスト) から読む\n「いいえ」: クリップボードから読む (typect の一覧を選んでコピーしておく)\n\n" +
            "テキストは、1 行に「キー名, 回数」「日付, 回数」「合計, 回数」のどれかを書いた形を読みます。",
            "typect から引き継ぐ", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        KeyCounter.ImportResult result;
        if (choice == DialogResult.Yes)
        {
            using var dialog = new OpenFileDialog { Filter = "すべてのファイル (*.*)|*.*|CSV・テキスト (*.csv;*.txt;*.tsv;*.log)|*.csv;*.txt;*.tsv;*.log" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            result = _counter.ImportFile(File.ReadAllBytes(dialog.FileName));
        }
        else if (choice == DialogResult.No)
        {
            var text = Clipboard.ContainsText() ? Clipboard.GetText() : null;
            if (string.IsNullOrWhiteSpace(text))
            {
                MessageBox.Show(this, "読めるものがありませんでした。", "typect から引き継ぐ", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            result = _counter.Import(text);
        }
        else return;
        _counter.Save();
        Reload();
        if (result.Duplicate)
        {
            MessageBox.Show(this, "この内容は取り込み済みです。二重に足さないよう、何もしませんでした。", "typect から引き継ぐ", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        MessageBox.Show(this,
            result.Total > 0 ? $"{result.Total:N0} 打を引き継ぎました (キー {result.Keys} 種類・{result.Days} 日分)。" : "打鍵数を読み取れませんでした。「キー名, 回数」の形か確かめてください。",
            "typect から引き継ぐ", MessageBoxButtons.OK, result.Total > 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void Reset()
    {
        if (MessageBox.Show(this, "打鍵数をすべて 0 に戻しますか?", "打鍵数", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        _counter.Reset();
        _counter.Save();
        Reload();
    }
}
