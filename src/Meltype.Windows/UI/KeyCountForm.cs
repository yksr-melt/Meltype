// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using Meltype.Config;
using Meltype.Input;

namespace Meltype.UI;

/// <summary>
/// 打鍵数 (設定アプリの「打鍵数」)。typect (タイプ数カウンター) のように、合計・今日・キーごと・日ごとの打鍵数を見せる。
/// typect で数えた分は「typect から引き継ぐ...」で足せる (一覧をコピーしたテキスト・CSV)。
/// </summary>
internal sealed class KeyCountForm : Form
{
    private readonly KeyCounter _counter;
    private readonly Label _summary = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8), Font = new Font("Yu Gothic UI", 12F) };
    private readonly ComboBox _mode = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly DataGridView _keyGrid = FormControls.ReadOnlyGrid();
    private readonly DataGridView _dayGrid = FormControls.ReadOnlyGrid();
    private readonly AnalysisView _analysis = new() { Dock = DockStyle.Top };
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 1000 };

    public KeyCountForm(MeltypeEngine engine)
    {
        _counter = engine.KeyCounter;
        Text = "Meltype 打鍵数";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(520, 560);
        MinimumSize = new Size(400, 360);
        Font = new Font("Yu Gothic UI", 9.5F);

        _keyGrid.Columns.Add("key", "キー");
        _keyGrid.Columns.Add("count", "回数");
        _keyGrid.Columns.Add("share", "割合");
        _dayGrid.Columns.Add("day", "日");
        _dayGrid.Columns.Add("count", "回数");

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var keyPage = new TabPage("キーごと");
        keyPage.Controls.Add(_keyGrid);
        var dayPage = new TabPage("日ごと");
        dayPage.Controls.Add(_dayGrid);
        // 分析は縦に長いので、窓が低いときはスクロールする
        var analysisPage = new TabPage("分析") { AutoScroll = true };
        analysisPage.Controls.Add(_analysis);
        tabs.TabPages.Add(analysisPage);
        tabs.TabPages.Add(keyPage);
        tabs.TabPages.Add(dayPage);

        var import = new Button { Text = "typect から引き継ぐ...", AutoSize = true };
        import.Click += (_, _) => Import();
        var reset = new Button { Text = "リセット...", AutoSize = true };
        reset.Click += (_, _) => Reset();
        var close = new Button { Text = "閉じる", AutoSize = true, DialogResult = DialogResult.Cancel };
        close.Click += (_, _) => Close();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        buttons.Controls.AddRange([close, reset, import]);

        Controls.Add(tabs);
        Controls.Add(_mode);
        Controls.Add(_summary);
        Controls.Add(buttons);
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

    private void UpdateSummary() =>
        _summary.Text = $"合計 {_counter.Total:N0} 打    今日 {_counter.OnDay(DateTime.Today):N0} 打";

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
        before == 0 ? "" : $" (前の 7 日間から {(now - before) * 100.0 / before:+0;-0;±0}%)";

    /// <summary>
    /// 分析: 数の一覧と、時間帯ごとの棒グラフ。棒グラフは文字の █ で描くと、フォントによって幅がずれるので描画する。
    /// 高さは中身から決める (外のタブがスクロールする)。読み上げ用に、同じ内容を Text に持つ。
    /// </summary>
    private sealed class AnalysisView : Control
    {
        private (string Label, string Value)[] _rows = [];
        private (string Label, string Value)[] _keys = [];
        private long[] _hours = new long[24];
        private int _peak = -1;
        private readonly Font _bold = new("Yu Gothic UI", 9.5F, FontStyle.Bold);

        public AnalysisView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = SystemColors.Window;
        }

        public void Show(KeyCounter.Analysis a)
        {
            _rows =
            [
                ("打った日数", $"{a.ActiveDays:N0} 日"),
                ("1 日の平均", $"{a.DailyAverage:N0} 打"),
                ("いちばん打った日", a.BestDay is null ? "-" : $"{a.BestDay} ({a.BestDayCount:N0} 打)"),
                ("続けて打った日数", $"{a.Streak:N0} 日"),
                ("この 7 日間", $"{a.Last7Days:N0} 打{Change(a.Last7Days, a.Previous7Days)}"),
                ("よく打つ時間帯", a.PeakHour < 0 ? "-" : $"{a.PeakHour} 時台"),
            ];
            _keys =
            [
                ("左手 / 右手 (英字・数字・記号)", $"{a.LeftHandShare:P0} / {(a.LeftHandShare == 0 ? 0 : 1 - a.LeftHandShare):P0}"),
                ("打ち直し (BackSpace・Delete)", $"{a.CorrectionShare:P1}"),
                ("スペース", $"{a.SpaceShare:P1}"),
                ("修飾キー (Shift・Ctrl・Alt・Win)", $"{a.ModifierShare:P1}"),
            ];
            _hours = a.Hours;
            _peak = a.PeakHour;
            Text = string.Join("\r\n", _rows.Concat(_keys).Select(r => $"{r.Label} {r.Value}"));
            Height = Draw(null);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            Draw(e.Graphics);
        }

        /// <summary>g があれば描き、描いたときの高さを返す (g が null なら高さだけ)。</summary>
        private int Draw(Graphics? g)
        {
            var margin = LogicalToDeviceUnits(12);
            var line = Font.Height + LogicalToDeviceUnits(6);
            var labelWidth = LogicalToDeviceUnits(220);
            var y = margin;

            void Rows((string Label, string Value)[] rows)
            {
                foreach (var (label, value) in rows)
                {
                    if (g is not null)
                    {
                        TextRenderer.DrawText(g, label, Font, new Point(margin, y), SystemColors.GrayText);
                        TextRenderer.DrawText(g, value, Font, new Point(margin + labelWidth, y), ForeColor);
                    }
                    y += line;
                }
            }

            void Heading(string text)
            {
                y += LogicalToDeviceUnits(10);
                if (g is not null) TextRenderer.DrawText(g, text, _bold, new Point(margin, y), ForeColor);
                y += line;
            }

            Rows(_rows);
            Heading("時間帯ごと");
            var chart = new Rectangle(margin, y, Math.Max(LogicalToDeviceUnits(200), Width - margin * 2), LogicalToDeviceUnits(110));
            if (g is not null) Hours(g, chart);
            y = chart.Bottom + Font.Height + LogicalToDeviceUnits(4);
            Heading("キーの使い方");
            Rows(_keys);
            return y + margin;
        }

        /// <summary>24 時間の棒グラフ。いちばん多い時間帯だけ濃い水色にする。目盛りの数字は 3 時間ごと。</summary>
        private void Hours(Graphics g, Rectangle bounds)
        {
            var max = Math.Max(1, _hours.Max());
            var slot = bounds.Width / 24F;
            var gap = Math.Max(1F, slot * 0.25F);
            using var bar = new SolidBrush(MeltypeLook.Sky);
            using var peak = new SolidBrush(MeltypeLook.SkyDeep);
            for (var h = 0; h < 24; h++)
            {
                var height = (float)bounds.Height * _hours[h] / max;
                if (height > 0)
                    g.FillRectangle(h == _peak ? peak : bar, bounds.X + h * slot + gap / 2, bounds.Bottom - height, slot - gap, height);
                if (h % 3 == 0)
                    TextRenderer.DrawText(g, h.ToString(CultureInfo.InvariantCulture), Font, new Point((int)(bounds.X + h * slot), bounds.Bottom + LogicalToDeviceUnits(2)), SystemColors.GrayText);
            }
            g.DrawLine(SystemPens.ControlDark, bounds.Left, bounds.Bottom, bounds.Right, bounds.Bottom);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _bold.Dispose();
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
