// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

public static class TimeRangeConversionTests
{
    private static List<string> ConvertTime(string typed)
    {
        var k = new Keyboard { CalculatorCandidates = true };
        k.Type(typed);
        k.Press(VirtualKeys.Convert);
        return k.Host.View?.Candidates.ToList() ?? [];
    }

    [Fact]
    public static void TimeRange_OffersDurationAfterCalculator()
    {
        foreach (var typed in new[] { "14:35-15:10", "1435~1510", "1435-1510" })
        {
            var candidates = ConvertTime(typed);
            Assert.Equal(typed, candidates.FirstOrDefault(), typed);
            foreach (var expected in new[] { "14:35〜15:10 (35分)", "14:35→15:10 (35分)", "14:35〜15:10", "14:35→15:10", "35分" })
                Assert.True(candidates.Contains(expected), typed + ": " + string.Join(",", candidates));
            if (typed == "1435-1510")
                Assert.True(candidates.IndexOf("-75") > 0 && candidates.IndexOf("-75") < candidates.IndexOf("35分"), string.Join(",", candidates));
        }
        Assert.True(ConvertTime("9:05~10:30").Contains("1時間25分"), "1 桁の時");
        Assert.True(ConvertTime("23:30-0:15").Contains("45分"), "翌日");
        Assert.True(ConvertTime("23:00-24:00").Contains("1時間"), "24 時終了");
        foreach (var typed in new[] { "25:00-1:00", "14:99-15:00", "10:00-10:00", "23:00-24:01", "2400-0100", "1-2" })
            Assert.True(!ConvertTime(typed).Any(c => c.Contains('〜')), typed);
    }

    [Fact]
    public static void StationTime_RequiresFourDigits()
    {
        Assert.True(ConvertTime("1435hatu").Contains("14:35発"), "発");
        Assert.True(ConvertTime("1510tyaku").Contains("15時10分着"), "着");
        Assert.True(!ConvertTime("1hatu").Any(c => c.Contains(':')), "1発");
    }
}
