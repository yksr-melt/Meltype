// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Drawing.Drawing2D;

namespace Meltype.UI;

/// <summary>
/// Meltype の画面 (打鍵数・リリースノート) の色・ロゴ・ボタン。色の役割と、ほかの画面との違いは docs/dev/VISUAL_DESIGN.md。
/// WinForms は OS のダークモードに合わせないので、ライトの色だけを持つ。
/// </summary>
internal static class MeltypeLook
{
    public static readonly Color Sky = Color.FromArgb(0x3A, 0xAE, 0xE8);
    /// <summary>白い地の上の文字に使う濃い水色 (Sky は文字には薄すぎる)。</summary>
    public static readonly Color SkyDeep = Color.FromArgb(0x16, 0x79, 0xB8);
    public static readonly Color SkySoft = Color.FromArgb(0xDD, 0xF1, 0xFC);
    public static readonly Color Pink = Color.FromArgb(0xFF, 0x8A, 0xB4);
    public static readonly Color PinkSoft = Color.FromArgb(0xFF, 0xDC, 0xE9);
    /// <summary>淡いピンクの地の上の文字と、リリースノートの強調に使う濃いピンク。</summary>
    public static readonly Color PinkDeep = Color.FromArgb(0xD2, 0x45, 0x7A);
    public static readonly Color Ink = Color.FromArgb(0x3A, 0x33, 0x48);
    public static readonly Color Muted = Color.FromArgb(0x8A, 0x7F, 0x95);
    public static readonly Color Line = Color.FromArgb(0xFF, 0xDD, 0xE9);
    /// <summary>窓の下のボタンの帯の地 (本文の白と分ける)。</summary>
    public static readonly Color Footer = Color.FromArgb(0xFF, 0xF5, 0xF9);

    /// <summary>Meltype のロゴ (トレイと同じアイコンの、size に近い大きさの画像)。</summary>
    public static Icon Logo(int size)
    {
        using var stream = typeof(MeltypeLook).Assembly.GetManifestResourceStream("Meltype.icon.ico")!;
        return new Icon(stream, size, size);
    }

    /// <summary>「Meltype」の文字のロゴ (README と同じ画像)。</summary>
    public static Image Wordmark()
    {
        // Bitmap は元のストリームを使い続けるので、写しを返す
        using var stream = typeof(MeltypeLook).Assembly.GetManifestResourceStream("Meltype.logo.png")!;
        using var image = new Bitmap(stream);
        return new Bitmap(image);
    }

    /// <summary>
    /// ボタンを平らにし、両端を丸くする (立体の既定のボタンは、白い画面の中で古く見える)。primary はその窓でいちばん押すもので、淡いピンクの地にする
    /// (白い文字を載せるとパステルの地では読みにくいので、濃いピンクの文字)。
    /// </summary>
    public static Button Flat(Button button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.AutoSize = true;
        button.MinimumSize = new Size(button.LogicalToDeviceUnits(88), button.LogicalToDeviceUnits(30));
        button.Padding = new Padding(10, 0, 10, 0);
        button.Cursor = Cursors.Hand;
        button.BackColor = primary ? PinkSoft : Color.White;
        button.ForeColor = primary ? PinkDeep : Ink;
        button.FlatAppearance.BorderColor = primary ? Pink : Line;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0xFF, 0xCB, 0xDE) : Footer;
        button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(0xFF, 0xB8, 0xD2) : PinkSoft;
        button.Paint += (_, e) => PaintRound(button, e.Graphics);
        return button;
    }

    /// <summary>WinForms のボタンは角を丸められないので、既定の描画の上に同じ色で描き直す。フォーカスは枠を濃くして見せる。</summary>
    private static void PaintRound(Button button, Graphics graphics)
    {
        var bounds = button.ClientRectangle;
        var hover = button.Enabled && bounds.Contains(button.PointToClient(Cursor.Position));
        var fill = !hover ? button.BackColor
            : Control.MouseButtons == MouseButtons.Left ? button.FlatAppearance.MouseDownBackColor
            : button.FlatAppearance.MouseOverBackColor;
        graphics.Clear(button.Parent?.BackColor ?? Color.White);
        FillRounded(graphics, bounds, bounds.Height / 2, fill, button.Focused ? PinkDeep : button.FlatAppearance.BorderColor);
        TextRenderer.DrawText(graphics, button.Text, button.Font, bounds, button.Enabled ? button.ForeColor : Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }

    /// <summary>角の丸い四角を塗り、細い線で囲む。</summary>
    public static void FillRounded(Graphics graphics, Rectangle bounds, int radius, Color fill, Color border)
    {
        // 線の太さのぶん内側に描く (右端と下端の線が切れないように)
        var area = new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
        var size = Math.Min(radius * 2, Math.Min(area.Width, area.Height));
        if (size <= 0) return;
        using var path = new GraphicsPath();
        path.AddArc(area.X, area.Y, size, size, 180, 90);
        path.AddArc(area.Right - size, area.Y, size, size, 270, 90);
        path.AddArc(area.Right - size, area.Bottom - size, size, size, 0, 90);
        path.AddArc(area.X, area.Bottom - size, size, size, 90, 90);
        path.CloseFigure();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(fill);
        graphics.FillPath(brush, path);
        using var pen = new Pen(border);
        graphics.DrawPath(pen, path);
    }
}
