// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

/// <summary>数字の後ろの母音 1 文字 (GPT-4o の 4o) を、確定のときに型番として英字にする (issue #1417)。</summary>
public static class ModelNumberTests
{
    [Fact]
    public static void Issue1417_DecidedOnCommitLikeUnits()
    {
        // 単位 (5min) と同じく、打った文字で決める。打っている間も、Enter で確定する形で見せる
        var k = new Keyboard();
        k.Type("4o");
        Assert.Equal("4o", k.Showing, "打っている間");
        k.Type("ku");
        Assert.Equal("4おく", k.Showing, "続けて 4oku と打てばかな");
    }
}
