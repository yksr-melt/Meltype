// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Utility;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

public static class ComiketConversionTests
{
    private static readonly System.Collections.Immutable.ImmutableArray<ComiketConversion.Comiket> Schedule = ComiketConversion.Parse("""
        # 回	初日	最終日
        109	2026-12-29	2026-12-31
        110	2027-08-14	2027-08-15
        """);

    private static List<string>? Candidates(int year, int month, int day) =>
        ComiketConversion.Candidates(new DateOnly(year, month, day), Schedule);

    [Fact]
    public static void BeforeTheOpeningDay_OffersTheEditionCountdownAndDates()
    {
        Assert.Equal(["C109", "C109まであと1日", "2026年12月29日(火)～12月31日(木)"], Candidates(2026, 12, 28));
    }

    [Fact]
    public static void CountdownStopsOnOpeningDayAndTheEditionChangesAfterTheLastDay()
    {
        foreach (var day in new[] { 29, 30, 31 })
            Assert.Equal(["C109", "2026年12月29日(火)～12月31日(木)"], Candidates(2026, 12, day));
        Assert.Equal(["C110", "C110まであと225日", "2027年8月14日(土)～8月15日(日)"], Candidates(2027, 1, 1));
        Assert.Null(Candidates(2027, 8, 16));
    }

    [Fact]
    public static void BundledScheduleIsReadable()
    {
        // 同梱した表 (tools/make-comiket.ts で作ったもの) を読める
        var keyboard = new Keyboard();
        keyboard.Type("komike ");
        Assert.Contains("コミックマーケット", keyboard.Host.View!.Candidates);
    }
}
