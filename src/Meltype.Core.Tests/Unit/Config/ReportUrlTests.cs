// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype.Tests;

/// <summary>設定アプリの「誤判定を報告…」の URL。</summary>
public static class ReportUrlTests
{
    [Fact]
    public static void MisdetectionReportUrl_FillsTheTemplateWithTheZenzaiSetting()
    {
        // zenzai の値は 2-misdetection.yml の選択肢と同じ文字列でないと選ばれない
        foreach (var (on, text) in new[] { (true, "使っている"), (false, "使っていない") })
        {
            var url = ProjectInfo.MisdetectionReportUrl(new Settings { UseZenzai = on });
            Assert.Contains("template=2-misdetection.yml", url);
            Assert.Contains($"zenzai={Uri.EscapeDataString(text)}", url);
        }
    }
}
