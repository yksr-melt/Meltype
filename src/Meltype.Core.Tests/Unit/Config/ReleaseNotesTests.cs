// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype.Tests;

/// <summary>更新したあとの初めての起動で、リリースノートを一度だけ見せる (issue #1207)。</summary>
public static class ReleaseNotesTests
{
    [Fact]
    public static void ReleaseNotes_AreShownOnceAfterAnUpdate()
    {
        Assert.True(new AppState { ReleaseNotesShown = "1.3.0" }.TakeReleaseNotes("1.3.1", firstRun: false, autoShow: true), "更新したら見せる");
        Assert.True(new AppState().TakeReleaseNotes("1.3.1", firstRun: false, autoShow: true), "この仕組みが無い版からの更新でも見せる");
        Assert.True(!new AppState().TakeReleaseNotes("1.3.1", firstRun: true, autoShow: true), "新しく入れたときは見せない");
        Assert.True(!new AppState().TakeReleaseNotes("?", firstRun: false, autoShow: true), "版が分からなければ見せない");

        var state = new AppState { ReleaseNotesShown = "1.3.0" };
        Assert.True(!state.TakeReleaseNotes("1.3.1", firstRun: false, autoShow: false), "設定で自動表示を OFF にしたら見せない");
        Assert.Equal("1.3.1", state.ReleaseNotesShown, "見せなくても、その版は見せたことにする");
        Assert.True(!state.TakeReleaseNotes("1.3.1", firstRun: false, autoShow: true), "見せた版では、次からは見せない");

        Assert.True(new Settings().ShowReleaseNotesAfterUpdate, "標準では更新後に見せる");
        Assert.True(!new Settings().ProfileValues().ContainsKey(nameof(Settings.ShowReleaseNotesAfterUpdate)), "プロファイルでは変えない");
    }

    [Fact]
    public static void ReleaseNotesAtStartup_AreNotShownBeforeTheFirstShownVersionIsKept()
    {
        // Mac・Linux には初めての起動の印が無いので、リリースノートを一度も見せていなければ初めての起動とする
        using var directory = new TempDirectory();
        Assert.True(!AppState.TakeReleaseNotesAtStartup(directory.Path, "1.3.0", autoShow: true), "初めての起動では見せない");
        Assert.True(!AppState.TakeReleaseNotesAtStartup(directory.Path, "1.3.0", autoShow: true), "同じ版で起動し直しても見せない");
        Assert.True(AppState.TakeReleaseNotesAtStartup(directory.Path, "1.3.1", autoShow: true), "更新したあとの初めての起動で見せる");
        Assert.True(!AppState.TakeReleaseNotesAtStartup(directory.Path, "1.3.1", autoShow: true), "一度だけ見せる");
    }

    [Fact]
    public static void ReleaseNotes_AreSplitIntoDecoratedLines()
    {
        const string markdown = """
            <p align="center"><img src="https://example.com/logo.png" alt="Meltype" width="480"></p>

            # Meltype v1.6.0

            説明の **強調** と `code` です。

            ## <img src="https://example.com/changed.svg" alt="変わったこと" width="480">

            - **項目** です (#1749)。
              - 入れ子です。
            - <img src="https://example.com/linux.svg" alt="Linux:" height="24"> **タグ** です。
            - [報告フォーム](https://example.com/report) から送れます。

            **Full Changelog**: https://example.com/compare
            """;

        var lines = ReleaseNotesMarkdown.Parse(markdown);

        var title = Find(lines, "Meltype v1.6.0");
        Assert.Equal(title, lines[0], "ロゴの HTML の行と、その後ろの空行は出さない");
        Assert.Equal(ReleaseNotesMarkdown.LineKind.Heading, title.Kind);
        Assert.Equal(1, title.HeadingLevel);

        var lead = Find(lines, "説明の 強調 と code です。");
        Assert.Equal(ReleaseNotesMarkdown.LineKind.Text, lead.Kind);
        Assert.Equal("説明の |強調| と |code| です。", string.Join("|", lead.Spans.Select(s => s.Text)));
        Assert.True(lead.Spans[1].Bold, "**強調** は太字");
        Assert.True(lead.Spans[3].Code, "`code` は等幅");

        var changed = Find(lines, "変わったこと");
        Assert.Equal(ReleaseNotesMarkdown.LineKind.Heading, changed.Kind);
        Assert.Equal(2, changed.HeadingLevel);

        var item = Find(lines, "項目 です (#1749)。");
        Assert.Equal(ReleaseNotesMarkdown.LineKind.Bullet, item.Kind);
        Assert.Equal(0, item.Indent);
        Assert.True(item.Spans[0].Bold, "箇条書きの中の **項目** は太字");

        var nested = Find(lines, "入れ子です。");
        Assert.Equal(ReleaseNotesMarkdown.LineKind.Bullet, nested.Kind);
        Assert.Equal(2, nested.Indent, "入れ子の字下げは残す");

        Assert.Equal(ReleaseNotesMarkdown.LineKind.Bullet, Find(lines, "Linux: タグ です。").Kind);

        var link = Find(lines, "報告フォーム から送れます。");
        Assert.Equal(ReleaseNotesMarkdown.LineKind.Bullet, link.Kind);

        var changelog = Find(lines, "Full Changelog: https://example.com/compare");
        Assert.True(changelog.Spans[0].Bold, "**Full Changelog** は太字");

        static ReleaseNotesMarkdown.Line Find(IReadOnlyList<ReleaseNotesMarkdown.Line> lines, string text) =>
            lines.Single(line => Plain(line) == text);
        static string Plain(ReleaseNotesMarkdown.Line line) => string.Concat(line.Spans.Select(s => s.Text));
    }

    [Fact]
    public static void ReleaseUrls_PointToTheTagAndTheList()
    {
        Assert.Equal("https://github.com/meltype/Meltype/releases/tag/v1.3.1-pre.3", ProjectInfo.ReleaseUrl("1.3.1-pre.3"));
        Assert.Equal("https://github.com/meltype/Meltype/releases", ProjectInfo.ReleasesUrl);
        Assert.True(!new Settings().ToJson().Contains(nameof(AppState.ReleaseNotesShown)), "config.json (プロファイル) には入れない");
    }
}
