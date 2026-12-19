// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype.Tests;

/// <summary>設定アプリの「GitHub で報告…」「誤判定を報告…」の URL。</summary>
public static class ReportUrlTests
{
    public static TheoryData<string, bool> Urls => new()
    {
        { nameof(ProjectInfo.BugReportUrl), false },
        { nameof(ProjectInfo.MisdetectionReportUrl), false },
        { nameof(ProjectInfo.MisdetectionReportUrl), true },
    };

    [Theory]
    [MemberData(nameof(Urls))]
    public static void ReportUrl_FillsFieldsThatTheTemplateHas(string name, bool useZenzai)
    {
        var settings = new Settings { UseZenzai = useZenzai };
        var url = new Uri(name == nameof(ProjectInfo.BugReportUrl) ? ProjectInfo.BugReportUrl(settings) : ProjectInfo.MisdetectionReportUrl(settings));
        // ひな形を選ぶ画面 (issues/new/choose) では、選んだあとに値が引き継がれない (issue #877)
        Assert.Equal("/meltype/Meltype/issues/new", url.AbsolutePath);
        var query = url.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));

        // GitHub は、ひな形に無い id の値も、選択肢に無い値も、何も言わずに捨てる
        var template = File.ReadAllLines(Path.Combine(RepositoryRoot(), ".github", "ISSUE_TEMPLATE", query["template"])).Select(line => line.Trim()).ToArray();
        foreach (var (id, value) in query.Where(p => p.Key != "template"))
        {
            var at = Array.IndexOf(template, $"id: {id}");
            Assert.True(at > 0, $"{query["template"]} に id: {id} の欄が無い");
            if (template[at - 1] == "- type: dropdown" && value != "")
                Assert.True(template.Contains($"- {value}"), $"{query["template"]} の {id} の選択肢に {value} が無い");
        }
    }

    private static string RepositoryRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Meltype.sln"))) dir = Path.GetDirectoryName(dir);
        Assert.True(dir is not null, "リポジトリ (Meltype.sln) が見つからない");
        return dir!;
    }
}
