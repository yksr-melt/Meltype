// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.InteropServices;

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
    /// 画面を前面に出す (設定アプリ「Meltype」から開いた画面が、その後ろに隠れないように)。
    /// ワークアラウンド: Meltype.exe には前面を切り替える権利が無く、Activate だけでは後ろに出た
    /// (トレイのクリックで「Meltype」を前に出したあとは、権利を設定アプリから渡しても、TopMost を切り替えても後ろのままだった)。
    /// 前面の窓のスレッドの入力につないでいる間は、権利が無くても前面を切り替えられる。
    /// </summary>
    public static void Raise(Form form)
    {
        var foreground = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var self = GetCurrentThreadId();
        var attached = foreground != self && AttachThreadInput(self, foreground, true);
        try
        {
            form.Activate();
        }
        finally
        {
            if (attached) AttachThreadInput(self, foreground, false);
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach, uint attachTo, bool on);

    /// <summary>出たときに <see cref="Raise"/> する画面にする (Show・ShowDialog のどちらで出しても)。</summary>
    public static T RaiseWhenShown<T>(T form) where T : Form
    {
        form.Shown += (_, _) => Raise(form);
        return form;
    }
}
