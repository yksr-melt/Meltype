// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Tests;

public static class QualityTests
{
    [Fact]
    public static void Quality_Corpus()
    {
        var result = Quality.Run();
        Quality.Print(result);
        // 基準: 全体 95% 以上、どのカテゴリーも 80% 以上。
        Assert.True(result.Rate >= 0.95, $"全体の正解率 {result.Rate:P1} が基準 (95%) を下回った");
        foreach (var (category, (pass, total)) in result.ByCategory)
        {
            Assert.True((double)pass / total >= 0.8, $"{category} の正解率 {(double)pass / total:P0} が基準 (80%) を下回った");
        }
    }
}
