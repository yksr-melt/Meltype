// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Meltype.SettingsApp;

/// <summary>
/// 使い方。半角/全角を押さずに打てること、困ったときのキーを説明し、下の欄で実際に打って試せる。
/// 「Meltype」のページから開く。初めて起動したときは、入力している Meltype (Windows は Meltype.exe、Mac・Linux は IME) が設定アプリを --welcome で起動して出す (AppState.TakeStartupScreen)。
/// </summary>
internal static class WelcomeWindow
{
    public static async Task Show(Window owner)
    {
        var section = 0;
        var body = new StackPanel { Spacing = 10, Classes = { "page" } };
        body.Children.Add(Section("基本", ref section));
        body.Children.Add(Pages.Card(Keys(
        [
            ("kyouhagoogledekensaku", "今日はgoogleで検索 (英単語だけ英字になる)"),
            ("Space", "変換 (英単語で終わっていれば、確定して空白)"),
            ("Enter", "確定"),
            ("← →", "変換する区切り (文節) を選ぶ"),
            // 一時停止のキーは Windows だけ (設定「一時停止のキー」)
            .. (OperatingSystem.IsWindows() ? [("Ctrl + 半角/全角", "Meltype を一時停止 / 再開")] : Array.Empty<(string, string)>()),
        ])));
        body.Children.Add(Section("思いどおりにならないとき", ref section));
        body.Children.Add(Pages.Card(
            Keys(
            [
                ("F10", "英字にする (次からその語は英字。覚えた語は設定の「学習」で見られます)"),
                ("F6 / F7", "ひらがな / カタカナにする (次からその語は日本語)"),
                ("Shift + Space", "英字になった語を、ローマ字として変換する (go → 語)"),
                ("Esc", "変換を取り消す・打った文字を消す"),
                // ユーザー辞書に登録するキーは、Meltype.exe が登録するホットキーなので Windows だけ
                .. (OperatingSystem.IsWindows() ? [("Ctrl + F7", "選んでいる語をユーザー辞書に登録する (読みは自動で入ります)")] : Array.Empty<(string, string)>()),
            ]),
            Paragraph("候補で少し止まると、その語の意味が出ます (設定で OFF にできます)。")));
        body.Children.Add(Section("困ったら", ref section));
        body.Children.Add(Paragraph(Help));

        // 「試してみる」はスクロールする本文の外に置く。本文の中だと、打っている途中にスクロールしたとき、
        // 欄だけが動いて変換中の文字・候補の窓が元の位置に残る
        var practice = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 70, FontSize = 16 };
        var trial = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(24, 4, 24, 12),
            Children =
            {
                Section("試してみる", ref section),
                Pages.Hint("下の欄をクリックして打ってみてください (例: kyouhameetinggaarimasu、nihongotoenglish)。"),
                practice,
            },
        };
        await Pages.Popup(owner, "Meltype の使い方", 640,
            new StackPanel { Children = { HeadingBand.Build("ようこそ Meltype へ", "半角/全角 を押さずに、日本語と英語をそのまま打てます。ローマ字で打った部分は日本語に、英単語は英字のままになります。"), body } },
            trial, close: "はじめる");
    }

    private static string Help =>
        OperatingSystem.IsWindows() ? "画面右下のタスクトレイの Meltype のアイコン (見当たらなければ「^」の中) をクリックして開く「Meltype」に、設定・ユーザー辞書 (ほかの日本語入力の辞書の取り込みもここ)・学習データ・不具合の報告があります。この画面は「Meltype」の最初のページの「使い方…」でまた開けます。"
        : OperatingSystem.IsMacOS() ? "メニューバーの入力メニューの「Meltype の設定…」で開く「Meltype」に、設定・ユーザー辞書 (ほかの日本語入力の辞書の取り込みもここ)・学習データ・不具合の報告があります。この画面は「Meltype」の最初のページの「使い方…」でまた開けます。"
        : "アプリの一覧の「Meltype」か、IBus・fcitx5 の設定から開く「Meltype」に、設定・ユーザー辞書 (ほかの日本語入力の辞書の取り込みもここ)・学習データ・不具合の報告があります。この画面は「Meltype」の最初のページの「使い方…」でまた開けます。";

    /// <summary>節の見出し。リリースノートと同じく、角の丸い淡い色の帯に載せる (ピンクと水色を交互に)。</summary>
    private static Border Section(string title, ref int index)
    {
        var pink = index++ % 2 == 0;
        var text = Themed(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.Bold }, TextBlock.ForegroundProperty, pink ? "MeltNotesSecondaryInk" : "MeltNotesPrimaryInk");
        return Themed(new Border
        {
            Child = text,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 3),
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
        }, Border.BackgroundProperty, pink ? "MeltNotesSecondarySoft" : "MeltNotesPrimarySoft");
    }

    private static TextBlock Paragraph(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    /// <summary>「キー | 説明」の表。キーは淡い水色の角の丸い札に等幅で書く。</summary>
    private static Grid Keys((string Key, string Description)[] rows)
    {
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowSpacing = 6, ColumnSpacing = 12 };
        foreach (var (key, description) in rows)
        {
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var row = table.RowDefinitions.Count - 1;
            var label = Themed(new Border
            {
                Child = Themed(new TextBlock { Text = key, FontFamily = new FontFamily("monospace"), FontWeight = FontWeight.Bold }, TextBlock.ForegroundProperty, "MeltNotesPrimaryInk"),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
            }, Border.BackgroundProperty, "MeltNotesPrimarySoft");
            var text = new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, row);
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            table.Children.Add(label);
            table.Children.Add(text);
        }
        return table;
    }

    private static T Themed<T>(T control, AvaloniaProperty property, string key) where T : Control
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }
}
