// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Meltype.Config;

namespace Meltype.SettingsApp;

/// <summary>
/// 設定アプリを開いて最初に出すページ。上に Meltype の有効 / 一時停止と動作モード (分類「Meltype」の設定)、
/// 下に版 (リリースノートとライセンスの全文は別の窓) と、データフォルダー (設定・辞書・学習データの置き場所) を開くボタン。
/// </summary>
internal static class AboutPage
{
    public const string Title = "Meltype";

    public static Control Build(Window owner, SettingsStore store, Control settings)
    {
        var message = Pages.Message();
        var folder = new SelectableTextBlock { Text = AppPaths.DataDirectory, FontFamily = "monospace" };
        var open = SettingEditors.Button("データフォルダーを開く", async () =>
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            if (!await owner.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(AppPaths.DataDirectory)))
                Pages.Show(message, "フォルダーを開けませんでした。上のパスをファイルマネージャーで開いてください。", error: true);
        });
        var editRomaji = SettingEditors.Button("ローマ字の表を編集", async () =>
        {
            var directory = Path.Combine(AppPaths.DataDirectory, "dictionaries");
            var file = new FileInfo(Path.Combine(directory, "romaji.txt"));
            try
            {
                Directory.CreateDirectory(directory);
                // すでに編集した表を上書きしない。エディターを起動する前にファイルを閉じる。
                if (!file.Exists)
                {
                    using var writer = new StreamWriter(file.Open(FileMode.CreateNew, FileAccess.Write));
                    writer.WriteLine("# 1 行に綴りとかなを空白で区切って書きます。保存後に Meltype を再起動してください。");
                    writer.WriteLine("# kz かん");
                }
                if (!await owner.Launcher.LaunchFileInfoAsync(file))
                    Pages.Show(message, $"テキストエディターで {file.FullName} を開いてください。", error: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Pages.Show(message, $"ローマ字の表を開けませんでした。{ex.Message}", error: true);
            }
        });
        var source = SettingEditors.Button("ソースコード", async () => await owner.Launcher.LaunchUriAsync(new Uri(ProjectInfo.SourceUrl)));
        Control[] home = OperatingSystem.IsWindows() ? [.. WindowsCards.Home()] : [Report(owner, store)];
        Control[] bottom = OperatingSystem.IsWindows() ? [.. WindowsCards.Bottom()] : [];
        return Pages.Layout(Title, "",
        [
            settings,
            .. home,
            Pages.Card(
                Pages.Heading($"Meltype {ProjectInfo.WithCommit(ProjectInfo.CoreVersion)}"),
                Pages.Hint("Copyright (C) 2026 雪代 / Yukishiro。GNU GPL v3 以降で配布する無保証のソフトウェアです。"),
                Pages.Row(
                    SettingEditors.Button("リリースノート…", async () => await ReleaseNotesWindow.Show(owner, store, updated: false)),
                    source,
                    SettingEditors.Button("ライセンス…", async () => await Pages.Popup(owner, "ライセンス", 640, Pages.Layout("ライセンス", "", License()))))),
            Pages.Card(
                Pages.Heading("データフォルダー"),
                Pages.Hint("設定 (config.json)・ユーザー辞書・学習データ・定型文・ログの置き場所です。"),
                folder,
                Pages.Row(open, editRomaji),
                message),
            .. bottom,
        ]);
    }

    private static SelectableTextBlock License() => new()
    {
        Text = "Copyright (C) 2026 雪代 / Yukishiro (@yksr_melt / @yksr-melt)\n\n" +
            "このプログラムはフリーソフトウェアです。GNU General Public License (バージョン 3、またはそれ以降のバージョン) の条件で再配布・改変できます。" +
            "このプログラムは無保証です。詳しくは GNU GPL を参照してください。\n" +
            "GPL v3 の条件で使えない (非公開で利用したい) 場合は、メールでご相談ください: " + ProjectInfo.Contact + "\n\n" +
            "変換エンジン Mozc は BSD-3-Clause ライセンスです。\n" +
            "英訳の候補・英字で書く語の候補・よく使う語の読みの一覧は JMdict (Electronic Dictionary Research and Development Group) を元にしています (CC BY-SA 4.0)。\n" +
            "候補の意味はウィクショナリー日本語版 (Wiktionary の執筆者) を元にしています (CC BY-SA 4.0)。\n" +
            "よく使う英単語の一覧は SCOWL (Copyright 2000-2018 by Kevin Atkinson) を元にしています。\n" +
            "絵文字の読みは Unicode CLDR を元にしています (Unicode License v3)。\n" +
            "同梱のライブラリ・辞書のライセンスは THIRD-PARTY-NOTICES を参照してください。",
        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
    };

    /// <summary>Mac 版・Linux 版の「不具合の報告・提案」。Windows 版は Meltype.exe の報告の画面を開く (<see cref="WindowsCards.Home"/>)。</summary>
    private static Border Report(Window owner, SettingsStore store)
    {
        var message = Pages.Message();
        var open = SettingEditors.Button("GitHub で報告…", async () =>
        {
            var url = ProjectInfo.BugReportUrl(store.Current, OperatingSystem.IsMacOS() ? "Mac" : "Linux");
            if (!await owner.Launcher.LaunchUriAsync(new Uri(url)))
                Pages.Show(message, $"ブラウザーを開けませんでした。{ProjectInfo.SourceUrl}/issues から報告してください。", error: true);
        });
        return Pages.Card(
            Pages.Heading("不具合の報告・提案"),
            Pages.Hint("Meltype の版と実行環境を入れた、GitHub の報告の画面を開きます。"),
            Pages.Row(open),
            message);
    }
}
