// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype.Tests;

/// <summary>設定アプリの「GitHub で報告…」の URL。</summary>
public static class ReportUrlTests
{
    [Fact]
    public static void BugReportUrl_FillsFieldsThatTheTemplateHas()
    {
        var url = new Uri(ProjectInfo.BugReportUrl(new Settings()));
        // ひな形を選ぶ画面 (issues/new/choose) では、選んだあとに値が引き継がれない (issue #877)
        Assert.Equal("/meltype/Meltype/issues/new", url.AbsolutePath);
        var query = url.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        Assert.Equal("1-bug.yml", query["template"]);

        // GitHub は、ひな形に無い id の値も、選択肢に無い値も、何も言わずに捨てる
        var template = File.ReadAllLines(Path.Combine(RepositoryRoot(), ".github", "ISSUE_TEMPLATE", "1-bug.yml"));
        foreach (var id in query.Keys.Where(k => k != "template"))
            Assert.True(template.Any(line => line.Trim() == $"id: {id}"), $"1-bug.yml に id: {id} の欄が無い");
        if (query["frontend"] != "")
            Assert.Contains($"- {query["frontend"]}", template.Select(line => line.Trim()));
    }

    private static string RepositoryRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Meltype.sln"))) dir = Path.GetDirectoryName(dir);
        Assert.True(dir is not null, "リポジトリ (Meltype.sln) が見つからない");
        return dir!;
    }
}
