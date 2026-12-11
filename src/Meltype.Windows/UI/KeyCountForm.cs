// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using Meltype.Config;
using Meltype.Input;

namespace Meltype.UI;

/// <summary>
/// 打鍵数 (設定アプリの「打鍵数」)。typect (タイプ数カウンター) のように、合計・今日・キーごと・日ごとの打鍵数を見せる。
/// 上に今日の数、その下にキーボード・よく打つキー・時間帯・日ごとの図 (<see cref="KeyCountAnalysis"/>) を 1 枚に並べる。
/// キーごと・日ごとの全部の一覧と、typect から引き継ぐ・リセットは、たまにしか使わないので「その他」のメニューに置く。
/// typect で数えた分は「typect から引き継ぐ...」で足せる (一覧をコピーしたテキスト・CSV)。
/// </summary>
internal sealed class KeyCountForm : Form
{
    private readonly KeyCounter _counter;
    private readonly KeyCountToday _summary = new() { Dock = DockStyle.Top };
    private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly KeyCountAnalysis _analysis = new() { Dock = DockStyle.Top };
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 1000 };

    public KeyCountForm(MeltypeEngine engine)
    {
        _counter = engine.KeyCounter;
        Text = "Meltype 打鍵数";
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Yu Gothic UI", 9.5F);
        BackColor = Color.White;
        ForeColor = MeltypeLook.Ink;
        Icon = MeltypeLook.Logo(32);
        Size = new Size(LogicalToDeviceUnits(700), LogicalToDeviceUnits(840));
        MinimumSize = new Size(LogicalToDeviceUnits(520), LogicalToDeviceUnits(420));

        // 図は縦に長いので、窓が低いときはスクロールする
        var content = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        content.Controls.Add(_analysis);

        var more = MeltypeLook.Flat(new Button { Text = "その他 ▾" });
        var menu = new ContextMenuStrip();
        menu.Items.Add("キーごと・日ごとの一覧...", null, (_, _) => ShowLists());
        menu.Items.Add("typect から引き継ぐ...", null, (_, _) => Import());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("リセット...", null, (_, _) => Reset());
        more.Click += (_, _) => menu.Show(more, new Point(0, more.Height));
        var close = MeltypeLook.Flat(new Button { Text = "閉じる", DialogResult = DialogResult.Cancel }, primary: true);
        close.Click += (_, _) => Close();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        buttons.Controls.AddRange([close, more]);
        var mode = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };
        mode.Controls.Add(new Label { Text = "数え方", AutoSize = true, ForeColor = MeltypeLook.Muted, Margin = new Padding(0, LogicalToDeviceUnits(9), LogicalToDeviceUnits(6), 0) });
        mode.Controls.Add(_mode);
        _mode.Margin = new Padding(0, LogicalToDeviceUnits(5), 0, 0);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = LogicalToDeviceUnits(52), BackColor = MeltypeLook.Footer, Padding = new Padding(LogicalToDeviceUnits(20), LogicalToDeviceUnits(10), LogicalToDeviceUnits(14), LogicalToDeviceUnits(8)) };
        footer.Controls.Add(buttons);
        footer.Controls.Add(mode);
        footer.Paint += (_, e) =>
        {
            using var line = new Pen(MeltypeLook.Line);
            e.Graphics.DrawLine(line, 0, 0, footer.Width, 0);
        };

        Controls.Add(content);
        Controls.Add(_summary);
        Controls.Add(footer);
        CancelButton = close;
        FormClosed += (_, _) => menu.Dispose();

        var modes = Enum.GetValues<KeyCountMode>();
        _mode.Items.AddRange([.. modes.Select(mode => SettingsCatalog.ChoiceName(typeof(KeyCountMode), mode))]);
        void ShowMode() => _mode.SelectedIndex = Array.IndexOf(modes, engine.Running.KeyCount);
        ShowMode();
        // 設定アプリで変えた値を出すときに書き戻さないよう、利用者が選んだときだけ受け取る
        _mode.SelectionChangeCommitted += (_, _) => engine.EditSettings(settings => settings.KeyCount = modes[_mode.SelectedIndex]);

        // 開いたままでも、図を今の数にする (数が変わったときだけ作り直す)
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
        _summary.Show(_counter.Total, [.. Enumerable.Range(0, 14).Select(i => _counter.OnDay(DateTime.Today.AddDays(i - 13)))]);

    private long _shownTotal = -1;

    private void Reload()
    {
        _shownTotal = _counter.Total;
        UpdateSummary();
        _analysis.Show(_counter.Analyze(DateTime.Today), _counter.TopKeys(), _counter.RecentDays());
    }

    /// <summary>キーごと・日ごとの全部の一覧 (開いたときの数)。</summary>
    private void ShowLists()
    {
        var keyGrid = FormControls.ReadOnlyGrid();
        keyGrid.Columns.Add("key", "キー");
        keyGrid.Columns.Add("count", "回数");
        keyGrid.Columns.Add("share", "割合");
        var keys = _counter.TopKeys();
        var total = Math.Max(1, keys.Sum(p => p.Value));
        foreach (var (key, count) in keys)
            keyGrid.Rows.Add(key, count.ToString("N0", CultureInfo.CurrentCulture), $"{100.0 * count / total:0.0}%");
        var dayGrid = FormControls.ReadOnlyGrid();
        dayGrid.Columns.Add("day", "日");
        dayGrid.Columns.Add("count", "回数");
        foreach (var (day, count) in _counter.RecentDays())
            dayGrid.Rows.Add(day, count.ToString("N0", CultureInfo.CurrentCulture));
        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(new TabPage("キーごと") { Controls = { keyGrid } });
        tabs.TabPages.Add(new TabPage("日ごと") { Controls = { dayGrid } });
        using var lists = new Form
        {
            Text = "打鍵数の一覧",
            Font = Font,
            Icon = Icon,
            StartPosition = FormStartPosition.CenterParent,
            Size = new Size(LogicalToDeviceUnits(420), LogicalToDeviceUnits(520)),
            ShowInTaskbar = false,
            Controls = { tabs },
        };
        lists.ShowDialog(this);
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
