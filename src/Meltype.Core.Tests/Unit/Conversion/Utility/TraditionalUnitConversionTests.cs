// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using Meltype.Conversion.Utility;
using Meltype.DevTools;

namespace Meltype.Tests;

/// <summary>数字 + 単位の読みに、単位の字とメートル法に直した大きさを出す (3しゃく → 3尺・約90.91cm、1ふぃーと → 1ft・約30.48cm)。</summary>
public static class TraditionalUnitConversionTests
{
    [Fact]
    public static void ImperialUnits_OfferMetricSize()
    {
        // 100 以上は整数 (10おんす は 283.5g でなく 283g)
        foreach (var (reading, expected) in new[]
        {
            ("1ふぃーと", "1ft|約30.48cm"), ("12いんち", "12in|約30.48cm"), ("1やーど", "1yd|約91.44cm"), ("3まいる", "3mi|約4.83km"),
            ("10おんす", "10oz|約283g"), ("5ぱうんど", "5lb|約2.27kg"), ("5ぽんど", "5lb|約2.27kg"), ("1がろん", "1gal|約3.79L"),
        })
            Assert.Equal(expected, string.Join("|", TraditionalUnitConversion.Candidates(reading)!));
    }

    [Fact]
    public static void Pound_OffersBothWeightAndCurrency()
    {
        var k = new TypingHarness.Keyboard();
        k.Type("5ponndo ");
        var date = ExchangeRates.Bundled!.Date.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
        Assert.True(k.Host.View!.Candidates.Contains("約2.27kg") && k.Host.View.Candidates.Any(c => c.EndsWith($"円（{date} のレート）", StringComparison.Ordinal)),
            string.Join(" ", k.Host.View.Candidates));
    }
}
