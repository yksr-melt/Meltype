// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using Meltype.Input;

namespace Meltype.UI;

/// <summary>
/// 打鍵数の画面 (<see cref="KeyCountForm"/>) に描く図の共通部分: 文字・色の濃さ・マウスを乗せたときの数。
/// 図は描いた場所を覚えておき、マウスの下の場所の数をツールチップに出す。
/// </summary>
internal abstract class KeyCountCanvas : Control
{
    private readonly List<(RectangleF Bounds, string Text)> _tips = [];
    private readonly ToolTip _tip = new() { InitialDelay = 0, ReshowDelay = 0 };
    private string? _shownTip;
    protected readonly Font Tiny = new("Yu Gothic UI", 7F);
    protected readonly Font Small = new("Yu Gothic UI", 8.5F);
    protected readonly Font Body = new("Yu Gothic UI", 9.5F);
    protected readonly Font Bold = new("Yu Gothic UI", 9.5F, FontStyle.Bold);
    protected readonly Font Heading = new("Yu Gothic UI", 11F, FontStyle.Bold);
    protected readonly Font Figure = new("Segoe UI Semibold", 13F);

    protected static readonly Color Ink = Color.FromArgb(0x1F, 0x2A, 0x44);
    protected static readonly Color Muted = Color.FromArgb(0x6B, 0x76, 0x8F);
    protected static readonly Color Empty = Color.FromArgb(0xEE, 0xF2, 0xF6);
    /// <summary>左手 / 右手の右手の色 (ロゴのペリウィンクル)。</summary>
    protected static readonly Color Peri = Color.FromArgb(0x73, 0x91, 0xEE);

    protected KeyCountCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Color.White;
    }

    protected int U(float logical) => LogicalToDeviceUnits((int)Math.Round(logical));

    /// <summary>g があれば描き、描いたときの高さを返す (g が null なら高さだけ)。</summary>
    protected abstract int Draw(Graphics? g);

    /// <summary>中身の高さに合わせる。高さは幅で変わるので、幅が変わるたびに呼ぶ。</summary>
    protected void Fit()
    {
        var height = Draw(null);
        if (Height != height) Height = height;
        Invalidate();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (IsHandleCreated) Fit();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        _tips.Clear();
        Draw(g);
    }

    protected void Tip(RectangleF bounds, string text) => _tips.Add((bounds, text));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var text = _tips.FindLast(t => t.Bounds.Contains(e.Location)).Text;
        if (text == _shownTip) return;
        _shownTip = text;
        if (text is null) _tip.Hide(this);
        else _tip.Show(text, this, e.X + U(14), e.Y + U(18));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _shownTip = null;
        _tip.Hide(this);
    }

    /// <summary>
    /// 数の多さの色。0 は灰色、少ないほど淡い水色、多いほど濃い水色。
    /// 平方根で伸ばす (よく打つキーの数は少ないキーの何十倍もあるので、そのままでは少ないキーがみな同じ淡さになる)。
    /// </summary>
    protected static Color Shade(long value, long max)
    {
        if (value <= 0 || max <= 0) return Empty;
        var t = Math.Sqrt((double)value / max);
        return t < 0.5
            ? Mix(Color.FromArgb(0xDC, 0xF0, 0xFC), MeltypeLook.Sky, t / 0.5)
            : Mix(MeltypeLook.Sky, Color.FromArgb(0x12, 0x5E, 0x96), (t - 0.5) / 0.5);
    }

    /// <summary>Shade の地に載せる文字の色 (濃い地なら白)。</summary>
    protected static Color OnShade(Color shade) => shade.GetBrightness() < 0.62F && shade != Empty ? Color.White : Ink;

    protected static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    protected static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected static void Fill(Graphics g, RectangleF r, float radius, Color color)
    {
        using var path = Rounded(r, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    protected static Size Measure(Graphics? g, string text, Font font) =>
        g is null ? TextRenderer.MeasureText(text, font) : TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding);

    protected static void Write(Graphics g, string text, Font font, float x, float y, Color color) =>
        TextRenderer.DrawText(g, text, font, new Point((int)x, (int)y), color, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

    protected static string N(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tip.Dispose();
            Tiny.Dispose();
            Small.Dispose();
            Body.Dispose();
            Bold.Dispose();
            Heading.Dispose();
            Figure.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>上の帯: 今日の打鍵数を大きく、きのうとの差と、14 日間の棒、これまでの合計。</summary>
internal sealed class KeyCountToday : KeyCountCanvas
{
    private long _total;
    private long[] _days = new long[14];
    private readonly Font _big = new("Segoe UI Semilight", 30F);

    /// <summary>days は古い順の 14 日分 (最後が今日)。</summary>
    public void Show(long total, long[] days)
    {
        if (total == _total && days.SequenceEqual(_days) && IsHandleCreated) return;
        (_total, _days) = (total, days);
        AccessibleName = $"今日 {N(days[^1])} 打、きのう {N(days[^2])} 打、合計 {N(total)} 打";
        Fit();
    }

    protected override int Draw(Graphics? g)
    {
        var height = U(112);
        if (g is null) return height;
        var left = U(20);
        var today = _days[^1];
        var yesterday = _days[^2];
        Write(g, "今日", Body, left, U(16), Muted);
        var number = N(today);
        var numberSize = Measure(g, number, _big);
        Write(g, number, _big, left - U(2), U(32), Ink);
        Write(g, "打", Body, left + numberSize.Width + U(4), U(32) + numberSize.Height - Measure(g, "打", Body).Height - U(6), Muted);
        var diff = today - yesterday;
        var (mark, color) = diff >= 0 ? ("▲", MeltypeLook.SkyDeep) : ("▼", Muted);
        Write(g, $"{mark} きのうより {N(Math.Abs(diff))}", Small, left, U(32) + numberSize.Height + U(2), color);

        // 右に 14 日間の棒 (今日だけ濃く)。上に合計
        var barsWidth = U(14 * 11);
        var right = Width - U(20);
        var bars = new RectangleF(right - barsWidth, U(46), barsWidth, U(44));
        var totalText = $"これまで {N(_total)} 打";
        Write(g, totalText, Small, right - Measure(g, totalText, Small).Width, U(18), Muted);
        var max = Math.Max(1, _days.Max());
        var slot = bars.Width / _days.Length;
        for (var i = 0; i < _days.Length; i++)
        {
            var h = Math.Max(U(3), bars.Height * _days[i] / max);
            var r = new RectangleF(bars.X + i * slot + U(1.5F), bars.Bottom - h, slot - U(3), h);
            Fill(g, r, U(2), i == _days.Length - 1 ? MeltypeLook.SkyDeep : _days[i] == 0 ? Empty : Color.FromArgb(0xB9, 0xE2, 0xF8));
            var day = DateTime.Today.AddDays(i - _days.Length + 1);
            Tip(new RectangleF(bars.X + i * slot, bars.Y, slot, bars.Height), $"{day:M/d (ddd)}  {N(_days[i])} 打");
        }
        Write(g, "14 日間", Small, bars.X, bars.Bottom + U(4), Muted);
        using var line = new Pen(Color.FromArgb(0xE6, 0xEA, 0xF0));
        g.DrawLine(line, 0, height - 1, Width, height - 1);
        return height;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _big.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// 分析: キーボードの図 (よく打つキーほど濃い)、1 日のリズム (24 時間の輪)、これまでの日々 (日ごとのます目)。
/// 読み上げ用に、同じ内容を AccessibleName に持つ。
/// </summary>
internal sealed class KeyCountAnalysis : KeyCountCanvas
{
    private KeyCounter.Analysis? _analysis;
    private Dictionary<string, long> _keys = [];
    private Dictionary<string, long> _days = [];
    private long _keyTotal;

    public void Show(KeyCounter.Analysis analysis, List<KeyValuePair<string, long>> keys, List<KeyValuePair<string, long>> days)
    {
        _analysis = analysis;
        _keys = keys.ToDictionary(p => p.Key, p => p.Value);
        _days = days.ToDictionary(p => p.Key, p => p.Value);
        _keyTotal = Math.Max(1, _keys.Values.Sum());
        var a = analysis;
        AccessibleName = string.Join("、",
            $"よく打つキー {string.Join(" ", keys.Take(5).Select(p => p.Key))}",
            $"左手 {a.LeftHandShare:P0}",
            $"よく打つ時間帯 {(a.PeakHour < 0 ? "-" : $"{a.PeakHour} 時台")}",
            $"続けて打った日数 {a.Streak} 日",
            $"この 7 日間 {N(a.Last7Days)} 打");
        Fit();
    }

    protected override int Draw(Graphics? g)
    {
        if (_analysis is not { } a) return 0;
        var margin = U(20);
        var width = Math.Max(U(300), Width - margin * 2);
        var y = U(16);
        y = Section(g, "キーボード", "よく打つキーほど濃い色", margin, y, width);
        y = Keyboard(g, margin, y, width) + U(14);
        y = Hands(g, a, margin, y, width) + U(28);
        y = Section(g, "1 日のリズム", "時間帯ごとの打鍵数", margin, y, width);
        y = Rhythm(g, a, margin, y, width) + U(28);
        y = Section(g, "これまでの日々", "1 ます 1 日", margin, y, width);
        return Calendar(g, margin, y, width) + U(20);
    }

    private int Section(Graphics? g, string title, string note, int x, int y, int width)
    {
        if (g is not null)
        {
            var size = Measure(g, title, Heading);
            Write(g, title, Heading, x, y, Ink);
            Write(g, note, Small, x + size.Width + U(10), y + size.Height - Measure(g, note, Small).Height - U(1), Muted);
        }
        return y + U(32);
    }

    // キーボードの図: JIS 配列。1 行に (名前, 表示, 幅) を並べる。幅の単位は 1 キーの幅、名前が null なら隙間。
    // 名前は KeyCounter.KeyName と同じ (左右のある修飾キーは 1 つにまとめて数えるので、左右のキーに同じ数を出す)
    private static readonly (string? Key, string Label, float Width)[][] Rows =
    [
        [("Esc", "Esc", 1), (null, "", 0.5F), ("F1", "F1", 1), ("F2", "F2", 1), ("F3", "F3", 1), ("F4", "F4", 1), (null, "", 0.25F),
            ("F5", "F5", 1), ("F6", "F6", 1), ("F7", "F7", 1), ("F8", "F8", 1), (null, "", 0.25F),
            ("F9", "F9", 1), ("F10", "F10", 1), ("F11", "F11", 1), ("F12", "F12", 1)],
        [("半角/全角", "半/全", 1), ("1", "1", 1), ("2", "2", 1), ("3", "3", 1), ("4", "4", 1), ("5", "5", 1), ("6", "6", 1), ("7", "7", 1),
            ("8", "8", 1), ("9", "9", 1), ("0", "0", 1), ("-", "-", 1), ("^", "^", 1), ("\\", "¥", 1), ("BackSpace", "BS", 1),
            (null, "", 0.25F), ("Delete", "Del", 1)],
        [("Tab", "Tab", 1.5F), ("Q", "Q", 1), ("W", "W", 1), ("E", "E", 1), ("R", "R", 1), ("T", "T", 1), ("Y", "Y", 1), ("U", "U", 1),
            ("I", "I", 1), ("O", "O", 1), ("P", "P", 1), ("@", "@", 1), ("[", "[", 1), ("Enter", "", 1.5F)],
        [("CapsLock", "英数", 1.75F), ("A", "A", 1), ("S", "S", 1), ("D", "D", 1), ("F", "F", 1), ("G", "G", 1), ("H", "H", 1), ("J", "J", 1),
            ("K", "K", 1), ("L", "L", 1), (";", ";", 1), (":", ":", 1), ("]", "]", 1), ("Enter", "Enter", 1.25F)],
        [("Shift", "Shift", 2.25F), ("Z", "Z", 1), ("X", "X", 1), ("C", "C", 1), ("V", "V", 1), ("B", "B", 1), ("N", "N", 1), ("M", "M", 1),
            (",", ",", 1), (".", ".", 1), ("/", "/", 1), ("\\", "_", 1), ("Shift", "Shift", 1.75F), (null, "", 1.25F), ("↑", "↑", 1)],
        [("Ctrl", "Ctrl", 1.5F), ("Win", "Win", 1.25F), ("Alt", "Alt", 1.25F), ("無変換", "無変換", 1.25F), ("Space", "", 4.5F),
            ("変換", "変換", 1.25F), ("カタカナ/ひらがな", "かな", 1.25F), ("Alt", "Alt", 1.25F), ("Ctrl", "Ctrl", 1.5F),
            (null, "", 0.25F), ("←", "←", 1), ("↓", "↓", 1), ("→", "→", 1)],
    ];

    // 右の矢印キーまで入れた幅 (キーの数)
    private const float KeyboardUnits = 18.25F;

    private int Keyboard(Graphics? g, int x, int y, int width)
    {
        // 広い窓でもキーが大きくなりすぎないように、1 キーの幅に上限を付ける
        var unit = Math.Min(width / KeyboardUnits, U(42));
        var height = unit * 0.92F;
        var gap = unit * 0.1F;
        var max = _keys.Count == 0 ? 0 : _keys.Values.Max();
        var top = (float)y;
        for (var row = 0; row < Rows.Length; row++)
        {
            // ファンクションキーの段は低くし、下を少し空ける
            var rowHeight = row == 0 ? height * 0.72F : height;
            var left = (float)x;
            foreach (var (key, label, w) in Rows[row])
            {
                var bounds = new RectangleF(left + gap / 2, top + gap / 2, unit * w - gap, rowHeight - gap);
                left += unit * w;
                if (key is null) continue;
                // Enter は 2 段にまたがる (上の段の幅 1.5・下の段の幅 1.25 で、右をそろえる)。下の段は上へのばして、上の段との隙間を埋め、名前を書く
                if (key == "Enter" && row == 3) bounds = bounds with { Y = bounds.Y - gap - rowHeight * 0.5F, Height = bounds.Height + gap + rowHeight * 0.5F };
                var count = _keys.GetValueOrDefault(key);
                if (g is not null) Keycap(g, bounds, label, Shade(count, max), unit);
                var merged = key is "Shift" or "Ctrl" or "Alt" or "Win" ? " (左右の合計)" : "";
                Tip(bounds, $"{key}{merged}  {N(count)} 打 ({100.0 * count / _keyTotal:0.0}%)");
            }
            top += rowHeight + (row == 0 ? gap * 2.5F : 0);
        }
        return (int)top;
    }

    /// <summary>キーの形: 下に少し濃い縁を付けて、押せるキーの厚みを出す。</summary>
    private void Keycap(Graphics g, RectangleF r, string label, Color face, float unit)
    {
        var radius = unit * 0.14F;
        var depth = Math.Max(1.5F, unit * 0.07F);
        Fill(g, r, radius, Mix(face, Color.FromArgb(0x5B, 0x6B, 0x8C), 0.22));
        Fill(g, r with { Height = r.Height - depth }, radius, face);
        if (label.Length == 0) return;
        // 入らなければ小さい文字にする (半/全・無変換など)
        var font = label.Length <= 2 ? Body : Small;
        var size = Measure(g, label, font);
        if (size.Width > r.Width - U(4))
        {
            font = Tiny;
            size = Measure(g, label, font);
        }
        Write(g, label, font, r.X + (r.Width - size.Width) / 2, r.Y + (r.Height - depth - size.Height) / 2, OnShade(face));
    }

    /// <summary>左手 / 右手の帯と、打ち直し・スペース・修飾キーの割合。</summary>
    private int Hands(Graphics? g, KeyCounter.Analysis a, int x, int y, int width)
    {
        var left = a.LeftHandShare;
        var right = left == 0 ? 0 : 1 - left;
        var leftText = $"左手 {left:P0}";
        var rightText = $"右手 {right:P0}";
        var barHeight = U(8);
        if (g is not null)
        {
            var labelWidth = U(72);
            Write(g, leftText, Bold, x, y, MeltypeLook.SkyDeep);
            Write(g, rightText, Bold, x + width - Measure(g, rightText, Bold).Width, y, Peri);
            var bar = new RectangleF(x + labelWidth, y + U(6), width - labelWidth * 2, barHeight);
            Fill(g, bar, barHeight / 2F, left + right == 0 ? Empty : Peri);
            if (left > 0) Fill(g, bar with { Width = (float)(bar.Width * left) }, barHeight / 2F, MeltypeLook.Sky);
            Tip(bar, "英字・数字・記号のキーを、タッチタイピングで打つ手で分けた割合");
            var facts = $"打ち直し (BackSpace・Delete) {a.CorrectionShare:P1}　　スペース {a.SpaceShare:P1}　　修飾キー {a.ModifierShare:P1}";
            Write(g, facts, Small, x, y + U(30), Muted);
        }
        return y + U(48);
    }

    /// <summary>
    /// 24 時間の輪: 時計のように真上を 0 時にして、時間帯ごとの数を外へのびる花びらで描く。いちばん多い時間帯は濃い色。
    /// 右に、日ごとの数 (1 日の平均・いちばん打った日・続けて打った日数・この 7 日間)。
    /// </summary>
    private int Rhythm(Graphics? g, KeyCounter.Analysis a, int x, int y, int width)
    {
        var size = Math.Min(U(220), width * 0.46F);
        if (g is not null)
        {
            var center = new PointF(x + size / 2, y + size / 2);
            var outer = size / 2 - U(16);
            var inner = outer * 0.38F;
            var max = Math.Max(1, a.Hours.Max());
            using (var ring = new Pen(Empty, 1F))
            {
                g.DrawEllipse(ring, center.X - inner, center.Y - inner, inner * 2, inner * 2);
                ring.DashPattern = [2F, 3F];
                g.DrawEllipse(ring, center.X - outer, center.Y - outer, outer * 2, outer * 2);
            }
            var petal = (float)(2 * Math.PI * inner / 24 * 0.62);
            for (var h = 0; h < 24; h++)
            {
                var angle = (h + 0.5) / 24 * 2 * Math.PI - Math.PI / 2;
                var (cos, sin) = ((float)Math.Cos(angle), (float)Math.Sin(angle));
                var length = (outer - inner - petal) * a.Hours[h] / max;
                var from = new PointF(center.X + cos * (inner + petal / 2), center.Y + sin * (inner + petal / 2));
                var to = new PointF(from.X + cos * length, from.Y + sin * length);
                using var pen = new Pen(h == a.PeakHour ? Color.FromArgb(0x12, 0x5E, 0x96) : a.Hours[h] == 0 ? Empty : Shade(a.Hours[h], max), petal)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                };
                g.DrawLine(pen, from, to);
                var tipRadius = inner + petal + (outer - inner - petal) * 0.5F;
                var hit = new PointF(center.X + cos * tipRadius, center.Y + sin * tipRadius);
                Tip(new RectangleF(hit.X - petal, hit.Y - petal, petal * 2, petal * 2), $"{h} 時台  {N(a.Hours[h])} 打");
                Tip(new RectangleF(to.X - petal, to.Y - petal, petal * 2, petal * 2), $"{h} 時台  {N(a.Hours[h])} 打");
            }
            foreach (var h in new[] { 0, 6, 12, 18 })
            {
                var angle = h / 24.0 * 2 * Math.PI - Math.PI / 2;
                var label = h.ToString(CultureInfo.InvariantCulture);
                var labelSize = Measure(g, label, Small);
                var at = new PointF(center.X + (float)Math.Cos(angle) * (outer + U(9)), center.Y + (float)Math.Sin(angle) * (outer + U(9)));
                Write(g, label, Small, at.X - labelSize.Width / 2F, at.Y - labelSize.Height / 2F, Muted);
            }
            if (a.PeakHour >= 0)
            {
                var peak = a.PeakHour.ToString(CultureInfo.InvariantCulture);
                var peakSize = Measure(g, peak, Figure);
                var unitSize = Measure(g, "時台", Small);
                var total = peakSize.Width + unitSize.Width + U(2);
                Write(g, peak, Figure, center.X - total / 2, center.Y - peakSize.Height / 2F - U(2), Ink);
                Write(g, "時台", Small, center.X - total / 2 + peakSize.Width + U(2), center.Y + peakSize.Height / 2F - unitSize.Height - U(4), Muted);
            }

            // 右の数
            (string Label, string Value, string Note)[] facts =
            [
                ("1 日の平均", $"{N(a.DailyAverage)} 打", $"{a.ActiveDays} 日打った"),
                ("この 7 日間", $"{N(a.Last7Days)} 打", Change(a.Last7Days, a.Previous7Days)),
                ("続けて打った日数", $"{a.Streak} 日", ""),
                ("いちばん打った日", a.BestDay is null ? "-" : $"{N(a.BestDayCount)} 打", a.BestDay ?? ""),
            ];
            var fx = x + size + U(24);
            var fy = y + U(6);
            foreach (var (label, value, note) in facts)
            {
                Write(g, label, Small, fx, fy, Muted);
                var valueSize = Measure(g, value, Figure);
                Write(g, value, Figure, fx, fy + U(16), Ink);
                if (note.Length > 0) Write(g, note, Small, fx + valueSize.Width + U(8), fy + U(16) + valueSize.Height - Measure(g, note, Small).Height - U(2), Muted);
                fy += (int)(size / facts.Length);
            }
        }
        return (int)(y + size);
    }

    private static string Change(long now, long before) =>
        before == 0 ? "" : $"前の 7 日間から {(now - before) * 100.0 / before:+0;-0;±0}%";

    /// <summary>これまでの日々: 1 列が 1 週間 (上が月曜)、右の端が今週。幅に入るだけの週を出す。</summary>
    private int Calendar(Graphics? g, int x, int y, int width)
    {
        var labelWidth = U(22);
        var cell = U(13);
        var gap = U(3);
        var weeks = Math.Clamp((width - labelWidth) / (cell + gap), 4, 53);
        var height = U(18) + 7 * (cell + gap) + U(28);
        if (g is null) return y + height;

        var today = DateTime.Today;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var start = monday.AddDays(-7 * (weeks - 1));
        var max = Math.Max(1, _days.Values.DefaultIfEmpty(0).Max());
        var top = y + U(18);
        foreach (var (row, label) in new[] { (0, "月"), (2, "水"), (4, "金") })
            Write(g, label, Small, x, top + row * (cell + gap) + (cell - Measure(g, label, Small).Height) / 2, Muted);
        for (var w = 0; w < weeks; w++)
        {
            var left = x + labelWidth + w * (cell + gap);
            var weekStart = start.AddDays(7 * w);
            // 月の名前は、その月に入った週の上に置く。左の端の週は、次の週で月が変わるなら置かない (名前が重なる)
            var month = weekStart.Month;
            if (w == 0 ? weekStart.AddDays(7).Month == month : weekStart.AddDays(-7).Month != month)
                Write(g, $"{month}月", Small, left, y, Muted);
            for (var d = 0; d < 7; d++)
            {
                var day = weekStart.AddDays(d);
                if (day > today) break;
                var count = _days.GetValueOrDefault(KeyCounter.DayKey(day));
                var r = new RectangleF(left, top + d * (cell + gap), cell, cell);
                Fill(g, r, U(3), Shade(count, max));
                if (day == today)
                {
                    using var pen = new Pen(Ink, U(1.5F));
                    using var path = Rounded(RectangleF.Inflate(r, U(1), U(1)), U(4));
                    g.DrawPath(pen, path);
                }
                Tip(r, $"{day:yyyy/M/d (ddd)}  {N(count)} 打");
            }
        }

        // 色の見本
        var legendY = top + 7 * (cell + gap) + U(8);
        var more = "多い";
        var right = x + labelWidth + weeks * (cell + gap) - gap;
        var lx = right - Measure(g, more, Small).Width;
        Write(g, more, Small, lx, legendY, Muted);
        foreach (var t in new[] { 1.0, 0.5, 0.2, 0.05, 0 })
        {
            lx -= cell + gap;
            Fill(g, new RectangleF(lx, legendY + U(1), cell, cell), U(3), Shade((long)(t * 1000), 1000));
        }
        var few = "少ない";
        Write(g, few, Small, lx - gap - Measure(g, few, Small).Width, legendY, Muted);
        return y + height;
    }
}
