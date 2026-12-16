// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

/// <summary>数字・記号を含む固有名詞 (yachi8000・.NET) を、数字・記号の前で区切ってかなや句読点にしない (issue #1013・#2660)。</summary>
public static class ProperNounSymbolsTests
{
    [Fact]
    public static void Issue1013_ManualLevelKeepsKana()
    {
        // 自動判定が OFF なら、ほかの固有名詞 (neovide) と同じく英字にしない
        var k = new Keyboard { Manual = true };
        k.Type("yachi8000\n");
        Assert.Equal("やち8000", k.Host.Document, "手動では英字にしない");
    }
}
