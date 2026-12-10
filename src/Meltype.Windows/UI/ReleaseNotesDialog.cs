// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;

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
        Font = MeltypeLook.Font(9.5F);
        BackColor = MeltypeLook.Background;
        ForeColor = MeltypeLook.Ink;
        Icon = MeltypeLook.Logo(32);
        Size = new Size(LogicalToDeviceUnits(640), LogicalToDeviceUnits(560));
        MinimumSize = new Size(LogicalToDeviceUnits(440), LogicalToDeviceUnits(320));

        var header = new MeltypeLook.Header
        {
            Text = updated ? $"Meltype {version} に更新しました" : $"Meltype {version}",
            Subtitle = notes is null ? "この版のリリースノートは、GitHub のリリースのページで見られます。" : "この版で新しくなったところです。",
        };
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
        // 本文は白い角の丸いカードに入れる (RichTextBox は角を丸められないので、余白を取ったパネルにカードを描く)
        var card = new Panel { Dock = DockStyle.Fill, Padding = new Padding(LogicalToDeviceUnits(18), LogicalToDeviceUnits(14), LogicalToDeviceUnits(10), LogicalToDeviceUnits(14)), BackColor = Color.White };
        card.Controls.Add(text);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(LogicalToDeviceUnits(16), LogicalToDeviceUnits(14), LogicalToDeviceUnits(16), LogicalToDeviceUnits(6)), Visible = notes is not null };
        body.Controls.Add(card);
        body.Paint += (_, e) =>
        {
            MeltypeLook.Smooth(e.Graphics);
            var bounds = card.Bounds;
            bounds.Inflate(LogicalToDeviceUnits(1), LogicalToDeviceUnits(1));
            MeltypeLook.Card(e.Graphics, bounds, LogicalToDeviceUnits(14));
        };
        // 白い地の四隅が、描いた枠の丸みからはみ出さないように切る
        card.SizeChanged += (_, _) =>
        {
            using var path = MeltypeLook.Rounded(new RectangleF(0, 0, card.Width, card.Height), LogicalToDeviceUnits(13));
            card.Region = new Region(path);
        };

        // 次に更新したときから自動で出さない (設定の「更新後にリリースノートを表示する」と同じ)
        var dontShow = new CheckBox { Text = "今後表示しない", AutoSize = true, Checked = !showAfterUpdate, ForeColor = MeltypeLook.Muted, Margin = new Padding(0, LogicalToDeviceUnits(10), 0, 0) };
        dontShow.CheckedChanged += (_, _) => setShowAfterUpdate?.Invoke(!dontShow.Checked);

        var close = new MeltypeLook.RoundButton("閉じる", primary: true) { DialogResult = DialogResult.OK, MinimumSize = new Size(LogicalToDeviceUnits(96), 0) };
        close.Click += (_, _) => Close();
        var page = new MeltypeLook.RoundButton("GitHub で見る");
        page.Click += (_, _) => Open(Config.ProjectInfo.ReleaseUrl(version));
        var all = new MeltypeLook.RoundButton("過去のリリースノート…");
        all.Click += (_, _) => Open(Config.ProjectInfo.ReleasesUrl);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        buttons.Controls.AddRange([close, page, all]);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = LogicalToDeviceUnits(52), Padding = new Padding(LogicalToDeviceUnits(14), LogicalToDeviceUnits(6), LogicalToDeviceUnits(12), LogicalToDeviceUnits(8)) };
        footer.Controls.Add(buttons);
        footer.Controls.Add(new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, Controls = { dontShow } });

        Controls.Add(body);
        Controls.Add(header);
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
        // 本文が無ければ、帯とボタンだけの高さにする
        if (notes is null)
        {
            MinimumSize = new Size(MinimumSize.Width, 0);
            ClientSize = new Size(ClientSize.Width, LogicalToDeviceUnits(84 + 16) + footer.Height);
        }
    }

    /// <summary>見出しは大きく太く水色に、強調は太字、インラインコードは等幅でピンクの地にする。箇条書きの「・」はピンク。リンクは文字だけ出す。</summary>
    private static void Render(RichTextBox text, string markdown)
    {
        var baseFont = text.Font;
        var first = true;
        foreach (var line in Config.ReleaseNotesMarkdown.Parse(markdown))
        {
            if (!first) text.AppendText("\n");
            first = false;
            var heading = line.Kind == Config.ReleaseNotesMarkdown.LineKind.Heading;
            var size = heading
                ? line.HeadingLevel switch { 1 => 15F, 2 => 12F, 3 => 10.5F, _ => baseFont.Size }
                : baseFont.Size;
            if (line.Kind == Config.ReleaseNotesMarkdown.LineKind.Bullet)
            {
                text.SelectionFont = baseFont;
                text.AppendText(new string(' ', line.Indent));
                text.SelectionColor = MeltypeLook.Pink;
                text.AppendText("・");
            }
            foreach (var span in line.Spans)
            {
                using var font = new Font(span.Code ? "Consolas" : baseFont.FontFamily.Name, size,
                    span.Bold || heading ? FontStyle.Bold : FontStyle.Regular);
                text.SelectionFont = font;
                text.SelectionColor = heading ? MeltypeLook.SkyDeep : span.Code ? MeltypeLook.PinkDeep : MeltypeLook.Ink;
                text.SelectionBackColor = span.Code ? MeltypeLook.PinkSoft : Color.White;
                text.AppendText(span.Text);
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
