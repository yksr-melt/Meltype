// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Utility;
using Meltype.Input;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

public static class OmikujiConversionTests
{
    [Fact]
    public static void Omikuji_ChangesAt4AmAndStaysTheSameUntilThen()
    {
        var evening = OmikujiConversion.Draw(new DateTime(2026, 12, 11, 4, 0, 0));
        Assert.Equal(evening, OmikujiConversion.Draw(new DateTime(2026, 12, 11, 22, 0, 0)));
        Assert.Equal(evening, OmikujiConversion.Draw(new DateTime(2026, 12, 12, 3, 59, 0)), "4 時までは前の日のおみくじ");
        Assert.StartsWith("【", evening, StringComparison.Ordinal);
        // 日によって運勢が変わる
        var fortunes = Enumerable.Range(0, 60).Select(d => OmikujiConversion.Draw(new DateTime(2026, 1, 1, 12, 0, 0).AddDays(d))).Select(t => t[..t.IndexOf('】', StringComparison.Ordinal)]).Distinct().Count();
        Assert.True(fortunes >= 5, fortunes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var k = new Keyboard(now: () => new DateTime(2026, 12, 11, 22, 0, 0));
        k.Type("omikuji ");
        k.Press(VirtualKeys.Space);
        Assert.Contains(evening, k.Host.View!.Candidates);
    }
}
