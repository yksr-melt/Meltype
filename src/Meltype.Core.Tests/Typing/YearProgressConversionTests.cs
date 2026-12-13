// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Utility;
using Meltype.Input;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

public static class YearProgressConversionTests
{
    [Fact]
    public static void ThisYear_OffersProgressAndDaysLeft()
    {
        Assert.Equal("2026年|令和8年|今年は94.2%経過|今年は残り21日", string.Join("|", YearProgressConversion.Candidates(new DateTime(2026, 12, 11, 15, 0, 0))));
        Assert.Equal("2027年|令和9年|今年は0.0%経過|今年は残り365日", string.Join("|", YearProgressConversion.Candidates(new DateTime(2027, 1, 1))));
        // 閏年の大晦日は 366 日のうち 365 日が過ぎた (切り捨てるので 100.0% にしない)
        Assert.Equal("2028年|令和10年|今年は99.7%経過|今年は残り1日", string.Join("|", YearProgressConversion.Candidates(new DateTime(2028, 12, 31, 23, 59, 0))));
        Assert.Equal("令和元年", EraConversion.LatestEraYear(2019));
        var k = new Keyboard(now: () => new DateTime(2026, 11, 10, 20, 5, 0));
        k.Type("kotosi ");
        k.Press(VirtualKeys.Space);
        Assert.True(k.Host.View!.Candidates.Contains("今年は残り52日"), string.Join(",", k.Host.View.Candidates));
    }
}
