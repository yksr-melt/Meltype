// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.UI;

/// <summary>
/// Meltype の画面 (打鍵数・リリースノート) の色・ロゴ・ボタン。色は設定アプリ (src/Meltype.Settings/MeltypeTheme.cs) と同じロゴの色。
/// WinForms は OS のダークモードに合わせないので、ライトの色だけを持つ。
/// </summary>
internal static class MeltypeLook
{
    public static readonly Color Sky = Color.FromArgb(0x3A, 0xAE, 0xE8);
    /// <summary>白い地の上の文字に使う濃い水色 (Sky は文字には薄すぎる)。</summary>
    public static readonly Color SkyDeep = Color.FromArgb(0x16, 0x79, 0xB8);
    public static readonly Color SkySoft = Color.FromArgb(0xE5, 0xF5, 0xFD);
    public static readonly Color Peri = Color.FromArgb(0x73, 0x91, 0xEE);
    public static readonly Color Pink = Color.FromArgb(0xFF, 0x8A, 0xB4);
    public static readonly Color Ink = Color.FromArgb(0x1F, 0x2A, 0x44);
    public static readonly Color Muted = Color.FromArgb(0x6B, 0x76, 0x8F);
    public static readonly Color Line = Color.FromArgb(0xE3, 0xE8, 0xF0);
    /// <summary>窓の下のボタンの帯の地 (本文の白と分ける)。</summary>
    public static readonly Color Footer = Color.FromArgb(0xF6, 0xFA, 0xFD);

    /// <summary>Meltype のロゴ (トレイと同じアイコンの、size に近い大きさの画像)。</summary>
    public static Icon Logo(int size)
    {
        using var stream = typeof(MeltypeLook).Assembly.GetManifestResourceStream("Meltype.icon.ico")!;
        return new Icon(stream, size, size);
    }

    /// <summary>
    /// ボタンを平らにする (立体の既定のボタンは、白い画面の中で古く見える)。primary はその窓でいちばん押すもので、水色の地にする。
    /// </summary>
    public static Button Flat(Button button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.AutoSize = true;
        button.MinimumSize = new Size(button.LogicalToDeviceUnits(88), button.LogicalToDeviceUnits(30));
        button.Padding = new Padding(10, 0, 10, 0);
        button.Cursor = Cursors.Hand;
        button.BackColor = primary ? Sky : Color.White;
        button.ForeColor = primary ? Color.White : Ink;
        button.FlatAppearance.BorderColor = primary ? Sky : Color.FromArgb(0xCF, 0xD8, 0xE6);
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0x2B, 0x9F, 0xDC) : SkySoft;
        button.FlatAppearance.MouseDownBackColor = primary ? SkyDeep : Color.FromArgb(0xCF, 0xEB, 0xFA);
        return button;
    }
}
