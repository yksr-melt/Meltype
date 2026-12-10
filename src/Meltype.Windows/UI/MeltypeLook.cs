// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Meltype.UI;

/// <summary>
/// Meltype の画面の色と、角の丸い部品。色は設定アプリ (src/Meltype.Settings/MeltypeTheme.cs) と Web サイトの水色・ペリウィンクル・ピンク。
/// WinForms は OS のダークモードに合わせないので、ライトの色だけを持つ。
/// </summary>
internal static class MeltypeLook
{
    public static readonly Color Sky = Color.FromArgb(0x3A, 0xAE, 0xE8);
    public static readonly Color SkyDeep = Color.FromArgb(0x16, 0x79, 0xB8);
    public static readonly Color SkySoft = Color.FromArgb(0xE5, 0xF5, 0xFD);
    public static readonly Color Pink = Color.FromArgb(0xFF, 0x8A, 0xB4);
    public static readonly Color PinkDeep = Color.FromArgb(0xCF, 0x38, 0x6F);
    public static readonly Color PinkSoft = Color.FromArgb(0xFF, 0xEE, 0xF4);
    public static readonly Color PeriSoft = Color.FromArgb(0xED, 0xF0, 0xFD);
    public static readonly Color Background = Color.FromArgb(0xF6, 0xFB, 0xFF);
    public static readonly Color Line = Color.FromArgb(0xE3, 0xE8, 0xF8);
    public static readonly Color Ink = Color.FromArgb(0x1F, 0x2A, 0x44);
    public static readonly Color Muted = Color.FromArgb(0x5D, 0x69, 0x84);

    public static Font Font(float size, FontStyle style = FontStyle.Regular) => new("Yu Gothic UI", size, style);

    /// <summary>Meltype のロゴ (トレイと同じアイコンの、size に近い大きさの画像)。</summary>
    public static Icon Logo(int size)
    {
        using var stream = typeof(MeltypeLook).Assembly.GetManifestResourceStream("Meltype.icon.ico")!;
        return new Icon(stream, size, size);
    }

    public static GraphicsPath Rounded(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (d <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>なめらかに描く (角の丸み・文字のふち)。</summary>
    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    /// <summary>角の丸いカードを描く (白い地に淡い線)。</summary>
    public static void Card(Graphics g, RectangleF bounds, float radius, Color? fill = null)
    {
        using var path = Rounded(bounds, radius);
        using var brush = new SolidBrush(fill ?? Color.White);
        using var pen = new Pen(Line);
        g.FillPath(brush, path);
        g.DrawPath(pen, path);
    }

    /// <summary>
    /// 画面の上の帯。淡い水色からピンクのグラデーションに、ロゴと見出し (Text)・小見出しを描く。
    /// 高さは文字の大きさから決める (DPI が変わっても文字が切れないように)。
    /// </summary>
    internal sealed class Header : Control
    {
        private string _subtitle = "";
        private readonly Font TextFont = Font(15F, FontStyle.Bold);
        private readonly Font _subtitleFont = Font(9.5F);

        public Header()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Dock = DockStyle.Top;
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Subtitle
        {
            get => _subtitle;
            set { _subtitle = value; Invalidate(); }
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Height = LogicalToDeviceUnits(84);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Smooth(g);
            using (var gradient = new LinearGradientBrush(ClientRectangle, SkySoft, PinkSoft, LinearGradientMode.Horizontal))
            {
                gradient.InterpolationColors = new ColorBlend { Colors = [SkySoft, PeriSoft, PinkSoft], Positions = [0F, 0.55F, 1F] };
                g.FillRectangle(gradient, ClientRectangle);
            }
            // 下の端に、ロゴの色の細い線
            using (var ribbon = new LinearGradientBrush(new Rectangle(0, Height - LogicalToDeviceUnits(3), Math.Max(1, Width), LogicalToDeviceUnits(3)), Sky, Pink, LinearGradientMode.Horizontal))
                g.FillRectangle(ribbon, 0, Height - LogicalToDeviceUnits(3), Width, LogicalToDeviceUnits(3));

            var logoSize = LogicalToDeviceUnits(48);
            var left = LogicalToDeviceUnits(20);
            using (var logo = Logo(logoSize))
                g.DrawIcon(logo, new Rectangle(left, (Height - logoSize) / 2, logoSize, logoSize));
            var textLeft = left + logoSize + LogicalToDeviceUnits(14);
            var titleHeight = TextRenderer.MeasureText(g, Text, TextFont).Height;
            var subtitleHeight = _subtitle.Length == 0 ? 0 : TextRenderer.MeasureText(g, _subtitle, _subtitleFont).Height;
            var top = (Height - titleHeight - subtitleHeight) / 2;
            var width = Width - textLeft - left;
            TextRenderer.DrawText(g, Text, TextFont, new Rectangle(textLeft, top, width, titleHeight), Ink, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (_subtitle.Length > 0)
                TextRenderer.DrawText(g, _subtitle, _subtitleFont, new Rectangle(textLeft, top + titleHeight, width, subtitleHeight), Muted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                TextFont.Dispose();
                _subtitleFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>角の丸いボタン。Primary は水色の地に白い文字 (その画面でいちばん押すもの)、それ以外は白い地に淡い線。</summary>
    internal sealed class RoundButton : Button
    {
        private bool _hover;
        private bool _pressed;

        public RoundButton(string text, bool primary = false)
        {
            Text = text;
            Primary = primary;
            AutoSize = true;
            Padding = new Padding(10, 3, 10, 3);
            Margin = new Padding(4);
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        /// <summary>水色の地にする。切り替えのボタン (打鍵数の「分析 / キーごと / 日ごと」) は、選んでいるものだけ Primary にする。</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Primary
        {
            get;
            set { field = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Smooth(g);
            g.Clear(Parent?.BackColor ?? Background);
            var bounds = new RectangleF(0.5F, 0.5F, Width - 1.5F, Height - 1.5F);
            using var path = Rounded(bounds, LogicalToDeviceUnits(10));
            var fill = Primary
                ? _pressed ? SkyDeep : _hover ? Color.FromArgb(0x2B, 0x9F, 0xDC) : Sky
                : _pressed ? SkySoft : _hover ? Color.FromArgb(0xF0, 0xF8, 0xFE) : Color.White;
            using (var brush = new SolidBrush(Enabled ? fill : Color.FromArgb(0xF2, 0xF4, 0xF8)))
                g.FillPath(brush, path);
            // キーボードで選んでいるときは、線を濃くして分かるようにする
            using (var pen = new Pen(Focused && ShowFocusCues ? SkyDeep : Primary ? fill : Line, Focused && ShowFocusCues ? 2F : 1F))
                g.DrawPath(pen, path);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, !Enabled ? Muted : Primary ? Color.White : Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
