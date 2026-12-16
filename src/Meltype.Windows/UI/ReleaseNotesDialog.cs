// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Meltype.UI;

/// <summary>
/// リリースノートを見せる (issue #1207)。更新したあとの初めての起動で一度だけ出し、設定アプリの「更新」→「リリースノート」からも開ける。
/// 中身は配布物に同梱したその版のリリースノート (docs/release-notes/&lt;版&gt;.md。GitHub のリリースにも同じ本文を載せる)。
/// 無ければ (開発中のビルド など) リリースのページへ案内する。読めなくても Meltype の動きには関係しない。
/// </summary>
internal sealed class ReleaseNotesDialog : Form
{
    private static ReleaseNotesDialog? _open;

    /// <summary>その版のリリースノートを出す (もう出ていれば前に出す)。updated なら「更新しました」と書く。</summary>
    public static void ShowFor(string version, bool updated, MeltypeEngine engine)
    {
        try
        {
            if (_open is { IsDisposed: false })
            {
                FormControls.Raise(_open);
                return;
            }
            _open = new ReleaseNotesDialog(version, updated, Bundled(version), engine.Settings.ShowReleaseNotesAfterUpdate, showAfterUpdate =>
            {
                // チェックは画面の操作から直接呼ばれるので、設定の保存や反映で例外が出ても画面を壊さない
                try
                {
                    if (engine.Settings.ShowReleaseNotesAfterUpdate == showAfterUpdate) return;
                    engine.EditSettings(settings => settings.ShowReleaseNotesAfterUpdate = showAfterUpdate);
                }
                catch (Exception ex)
                {
                    Diagnostics.Log.Warn($"リリースノートの自動表示の設定を変えられませんでした: {ex.Message}");
                }
            });
            FormControls.RaiseWhenShown(_open).Show();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Warn($"リリースノートを出せませんでした: {ex.Message}");
        }
    }

    internal ReleaseNotesDialog(string version, bool updated, string? notes, bool showAfterUpdate = true, Action<bool>? setShowAfterUpdate = null)
    {
        Text = $"Meltype {version} のリリースノート";
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Yu Gothic UI", 9.5F);
        BackColor = MeltypeLook.Footer;
        ForeColor = MeltypeLook.Ink;
        Icon = MeltypeLook.Logo(32);
        Size = new Size(LogicalToDeviceUnits(640), LogicalToDeviceUnits(660));
        MinimumSize = new Size(LogicalToDeviceUnits(440), LogicalToDeviceUnits(400));

        // 上: 水色からピンクの帯の真ん中に、ロゴと「更新しました」
        var logoSize = LogicalToDeviceUnits(64);
        var logo = new PictureBox { Image = MeltypeLook.Logo(logoSize).ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(logoSize, logoSize), BackColor = Color.Transparent, Anchor = AnchorStyles.None, Margin = new Padding(0, LogicalToDeviceUnits(8), 0, LogicalToDeviceUnits(16)) };
        var title = new Label { Text = updated ? $"Meltype {version} に更新しました" : $"Meltype {version}", AutoSize = true, Font = new Font("Yu Gothic UI", 13F, FontStyle.Bold), BackColor = Color.Transparent, Anchor = AnchorStyles.None, Margin = new Padding(0) };
        var intro = new Label
        {
            Text = notes is null ? "この版のリリースノートは、GitHub のリリースのページで見られます。" : "新しい機能・直した不具合など、この版で変わったことです。",
            AutoSize = true,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.None,
            Margin = new Padding(0, LogicalToDeviceUnits(2), 0, 0),
        };
        var heading = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 3, Padding = new Padding(LogicalToDeviceUnits(20), LogicalToDeviceUnits(16), LogicalToDeviceUnits(20), LogicalToDeviceUnits(14)) };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heading.Controls.Add(logo, 0, 0);
        heading.Controls.Add(title, 0, 1);
        heading.Controls.Add(intro, 0, 2);
        heading.Paint += (_, e) => PaintHeading(e.Graphics, heading.ClientRectangle, logo.Bounds);
        heading.Resize += (_, _) => heading.Invalidate();

        var text = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            BackColor = Color.White,
            ForeColor = MeltypeLook.Ink,
            BorderStyle = BorderStyle.None,
            DetectUrls = false,
        };
        // 本文は、淡いピンクの地に置いた角の丸い白いカードに載せる
        var card = new Panel { Dock = DockStyle.Fill, Padding = new Padding(LogicalToDeviceUnits(20), LogicalToDeviceUnits(16), LogicalToDeviceUnits(10), LogicalToDeviceUnits(16)) };
        card.Controls.Add(text);
        card.Paint += (_, e) => MeltypeLook.FillRounded(e.Graphics, card.ClientRectangle, LogicalToDeviceUnits(16), Color.White, MeltypeLook.Line);
        card.Resize += (_, _) => card.Invalidate();
        var textPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(LogicalToDeviceUnits(16), LogicalToDeviceUnits(14), LogicalToDeviceUnits(16), LogicalToDeviceUnits(4)), Visible = notes is not null };
        textPanel.Controls.Add(card);

        // 次に更新したときから自動で出さない (設定の「更新後にリリースノートを表示する」と同じ)
        var dontShow = new CheckBox { Text = "今後表示しない", AutoSize = true, Checked = !showAfterUpdate, ForeColor = MeltypeLook.Muted, Margin = new Padding(0, LogicalToDeviceUnits(7), 0, 0) };
        dontShow.CheckedChanged += (_, _) => setShowAfterUpdate?.Invoke(!dontShow.Checked);

        var close = MeltypeLook.Flat(new Button { Text = "閉じる", DialogResult = DialogResult.OK }, primary: true);
        close.Click += (_, _) => Close();
        var page = MeltypeLook.Flat(new Button { Text = "GitHub で見る" });
        page.Click += (_, _) => Open(Config.ProjectInfo.ReleaseUrl(version));
        var all = MeltypeLook.Flat(new Button { Text = "過去のリリースノート..." });
        all.Click += (_, _) => Open(Config.ProjectInfo.ReleasesUrl);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        buttons.Controls.AddRange([close, page, all]);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = LogicalToDeviceUnits(52), BackColor = MeltypeLook.Footer, Padding = new Padding(LogicalToDeviceUnits(20), LogicalToDeviceUnits(10), LogicalToDeviceUnits(14), LogicalToDeviceUnits(8)) };
        footer.Controls.Add(buttons);
        footer.Controls.Add(new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, Controls = { dontShow } });

        Controls.Add(textPanel);
        Controls.Add(heading);
        Controls.Add(footer);
        AcceptButton = close;
        CancelButton = close;
        // WinForms の TextBox は、選択範囲をコードで指定していないと最初のフォーカスで中身を全選択する (TextBox.OnGotFocus)。
        // 本文は RichTextBox に替えたので全選択は起きないが、開いたときは「閉じる」にフォーカスを置く。
        ActiveControl = close;
        Shown += (_, _) =>
        {
            // 書式は RichTextBox のハンドルができてからでないと付かないので、表示するときに描く
            if (notes is not null && text.TextLength == 0) Render(text, notes);
            text.Select(0, 0);
            close.Focus();
        };
        // 本文が無ければ、見出しとボタンだけの高さにする
        if (notes is null)
        {
            MinimumSize = new Size(MinimumSize.Width, 0);
            ClientSize = new Size(ClientSize.Width, heading.PreferredSize.Height + footer.Height);
        }
    }

    /// <summary>水色からピンクの帯に、白い水玉と、ロゴを載せる白い丸を描く。</summary>
    private void PaintHeading(Graphics graphics, Rectangle bounds, Rectangle logo)
    {
        // 幅か高さが 0 だと LinearGradientBrush が例外を出す (窓を最小化したとき)
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using (var sky = new LinearGradientBrush(bounds, MeltypeLook.SkySoft, MeltypeLook.PinkSoft, LinearGradientMode.Horizontal))
            graphics.FillRectangle(sky, bounds);

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var dot = new SolidBrush(Color.FromArgb(110, Color.White));
        // 左端・右端からの距離 (水玉の外側の端まで)・上からの位置・直径
        foreach (var (left, top, size) in new[] { (-20, 84, 76), (70, 30, 24), (28, 22, 14), (118, 74, 12) })
            graphics.FillEllipse(dot, LogicalToDeviceUnits(left), LogicalToDeviceUnits(top), LogicalToDeviceUnits(size), LogicalToDeviceUnits(size));
        foreach (var (right, top, size) in new[] { (-16, -20, 80), (84, 52, 26), (26, 88, 18), (136, 24, 12) })
            graphics.FillEllipse(dot, bounds.Right - LogicalToDeviceUnits(right + size), LogicalToDeviceUnits(top), LogicalToDeviceUnits(size), LogicalToDeviceUnits(size));
        logo.Inflate(LogicalToDeviceUnits(8), LogicalToDeviceUnits(8));
        graphics.FillEllipse(Brushes.White, logo);
    }

    /// <summary>版の見出しは大きく太く Meltype の水色に、節の見出しは淡いピンクと水色の地を交互に敷き、強調は太字、インラインコードは等幅で淡い水色の地に出す。箇条書きの「・」はピンク。リンクは文字だけ出す。</summary>
    private static void Render(RichTextBox text, string markdown)
    {
        var baseFont = text.Font;
        var first = true;
        var section = 0;
        var bulletWidth = TextRenderer.MeasureText("・", baseFont, Size.Empty, TextFormatFlags.NoPadding).Width;
        foreach (var line in Config.ReleaseNotesMarkdown.Parse(markdown))
        {
            if (!first) text.AppendText("\n");
            first = false;
            var heading = line.Kind == Config.ReleaseNotesMarkdown.LineKind.Heading;
            // 節の見出し (##)。地の色が文字の端に詰まらないよう、前後に空白を入れる
            var band = heading && line.HeadingLevel == 2;
            var (ink, back) = !heading ? (text.ForeColor, text.BackColor)
                : !band ? (MeltypeLook.SkyDeep, text.BackColor)
                : section++ % 2 == 0 ? (MeltypeLook.PinkDeep, MeltypeLook.PinkSoft)
                : (MeltypeLook.SkyDeep, MeltypeLook.SkySoft);
            // 折り返した行を「・」の後ろの文字にそろえる
            text.SelectionHangingIndent = line.Kind == Config.ReleaseNotesMarkdown.LineKind.Bullet ? bulletWidth : 0;
            var size = heading
                ? line.HeadingLevel switch { 1 => 15F, 2 => 12F, 3 => 10.5F, _ => baseFont.Size }
                : baseFont.Size;
            if (line.Kind == Config.ReleaseNotesMarkdown.LineKind.Bullet)
            {
                text.SelectionFont = baseFont;
                text.SelectionBackColor = text.BackColor;
                text.AppendText(new string(' ', line.Indent));
                text.SelectionColor = MeltypeLook.Pink;
                text.AppendText("・");
            }
            foreach (var span in line.Spans)
            {
                using var font = new Font(span.Code ? "Consolas" : baseFont.FontFamily.Name, size,
                    span.Bold || heading ? FontStyle.Bold : FontStyle.Regular);
                text.SelectionFont = font;
                text.SelectionColor = ink;
                text.SelectionBackColor = span.Code ? MeltypeLook.SkySoft : back;
                text.AppendText(band ? $" {span.Text} " : span.Text);
            }
        }
        text.Select(0, 0);
    }

    /// <summary>配布物に同梱したリリースノート (無い・読めなければ null)。</summary>
    private static string? Bundled(string version)
    {
        try
        {
            var file = Path.Combine(AppContext.BaseDirectory, "release-notes", $"{version}.md");
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Warn($"リリースノートを読めませんでした: {ex.Message}");
            return null;
        }
    }

    private static void Open(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Warn($"リリースのページを開けませんでした: {ex.Message}");
        }
    }
}
