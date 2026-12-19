// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

public static class ComiketConversionTests
{
    private static IReadOnlyList<string> Candidates(DateTime now, string keys = "komike")
    {
        var keyboard = new Keyboard(now: () => now);
        keyboard.Type(keys + " ");
        return keyboard.Host.View!.Candidates;
    }

    [Fact]
    public static void OnlyTheWholeReadingOffersTheSchedule()
    {
        var evening = new DateTime(2026, 12, 28, 23, 59, 0);
        var candidates = Candidates(evening);
        Assert.Contains("コミックマーケット", candidates);
        Assert.Contains("C109", candidates);
        Assert.Contains("C109まであと1日", candidates);
        Assert.Contains("2026年12月29日(火)～12月31日(木)", candidates);
        Assert.DoesNotContain("C109", Candidates(evening, "komiketto"));
    }

    [Fact]
    public static void CountdownStopsOnOpeningDayAndTheEditionChangesAfterTheLastDay()
    {
        foreach (var day in new[] { 29, 30, 31 })
        {
            var candidates = Candidates(new DateTime(2026, 12, day));
            Assert.Contains("C109", candidates);
            Assert.DoesNotContain(candidates, c => c.Contains("まであと", StringComparison.Ordinal));
        }

        var next = Candidates(new DateTime(2027, 1, 1));
        Assert.DoesNotContain("C109", next);
        Assert.Contains("C110", next);
        Assert.Contains("C110まであと225日", next);
        Assert.Contains("2027年8月14日(土)～8月15日(日)", next);
    }

    [Fact]
    public static void FullNameRemainsWhenNoScheduleIsKnown()
    {
        var candidates = Candidates(new DateTime(2099, 1, 1));
        Assert.Contains("コミックマーケット", candidates);
        Assert.DoesNotContain("C110", candidates);
    }
}
