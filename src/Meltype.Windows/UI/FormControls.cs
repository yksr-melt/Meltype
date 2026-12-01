// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.UI;

/// <summary>画面で共通の部品と、画面の出し方。</summary>
internal static class FormControls
{
    /// <summary>行ごとに選ぶ、読み取り専用の一覧。</summary>
    public static DataGridView ReadOnlyGrid() => new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        RowHeadersVisible = false,
        BackgroundColor = SystemColors.Window,
    };

    /// <summary>入力の誤りなどを出す赤い文字のラベル。</summary>
    public static Label ErrorLabel() => new() { AutoSize = true, ForeColor = Color.Firebrick, Padding = new Padding(0, 6, 0, 0) };

    /// <summary>
    /// 画面をいちばん手前に出す (設定アプリ「Meltype」から開いた画面が、その後ろに隠れないように)。
    /// ワークアラウンド: 前面を切り替える権利は設定アプリが渡すが (WindowsCards.AllowMeltypeToForeground)、トレイのクリックで「Meltype」を
    /// 前に出した直後は、1 回目に開いた画面が後ろに出た。TopMost の切り替えは前面の権利が無くても重なりの順を変えられる。
    /// </summary>
    public static void Raise(Form form)
    {
        form.TopMost = true;
        form.TopMost = false;
        form.Activate();
    }

    /// <summary>出たときに <see cref="Raise"/> する画面にする (Show・ShowDialog のどちらで出しても)。</summary>
    public static T RaiseWhenShown<T>(T form) where T : Form
    {
        form.Shown += (_, _) => Raise(form);
        return form;
    }
}
