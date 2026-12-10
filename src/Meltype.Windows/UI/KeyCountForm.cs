// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using Meltype.Config;
using Meltype.Input;

namespace Meltype.UI;

/// <summary>
/// 打鍵数 (設定アプリの「打鍵数」)。typect (タイプ数カウンター) のように、合計・今日・キーごと・日ごとの打鍵数を見せる。
/// 上に今日の数、「分析」にキーボード・時間帯・日ごとの図 (<see cref="KeyCountAnalysis"/>)。
/// typect で数えた分は「typect から引き継ぐ...」で足せる (一覧をコピーしたテキスト・CSV)。
/// </summary>
internal sealed class KeyCountForm : Form
{
    private readonly KeyCounter _counter;
    private readonly KeyCountToday _summary = new() { Dock = DockStyle.Top };
    private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly DataGridView _keyGrid = FormControls.ReadOnlyGrid();
    private readonly DataGridView _dayGrid = FormControls.ReadOnlyGrid();
    private readonly KeyCountAnalysis _analysis = new() { Dock = DockStyle.Top };
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 1000 };

    public KeyCountForm(MeltypeEngine engine)
    {
        _counter = engine.KeyCounter;
        Text = "Meltype 打鍵数";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(LogicalToDeviceUnits(680), LogicalToDeviceUnits(820));
        // 幅の下限は、下の「数え方」とボタンが 1 行に並ぶ幅
        MinimumSize = new Size(LogicalToDeviceUnits(600), LogicalToDeviceUnits(420));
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
        var analysisPage = new TabPage("分析") { AutoScroll = true, BackColor = Color.White };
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
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        buttons.Controls.AddRange([close, reset, import]);
        var mode = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false };
        mode.Controls.Add(new Label { Text = "数え方", AutoSize = true, Margin = new Padding(3, 8, 3, 0) });
        mode.Controls.Add(_mode);
        _mode.Margin = new Padding(3, 4, 3, 3);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = LogicalToDeviceUnits(40), Padding = new Padding(6, 4, 6, 4) };
        footer.Controls.Add(buttons);
        footer.Controls.Add(mode);

        Controls.Add(tabs);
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

    private void UpdateSummary() =>
        _summary.Show(_counter.Total, [.. Enumerable.Range(0, 14).Select(i => _counter.OnDay(DateTime.Today.AddDays(i - 13)))]);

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
        _analysis.Show(_counter.Analyze(DateTime.Today), _counter.TopKeys(), _counter.RecentDays());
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
