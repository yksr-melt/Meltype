// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Utility;
using Meltype.Input;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

public static class DiceConversionTests
{
    [Fact]
    public static void Dice_RollsOnceForTheConversion()
    {
        var random = new Random(1);
        for (var i = 0; i < 100; i++)
        {
            var candidates = DiceConversion.Roll("2d6", random)!;
            var total = int.Parse(candidates[0], System.Globalization.CultureInfo.InvariantCulture);
            var rolls = candidates[1]["2d6 = ".Length..candidates[1].LastIndexOf(" = ", StringComparison.Ordinal)].Split(" + ").Select(int.Parse).ToList();
            Assert.True(total is >= 2 and <= 12 && rolls.Count == 2 && rolls.All(r => r is >= 1 and <= 6) && rolls.Sum() == total, string.Join(" / ", candidates));
            Assert.EndsWith(" = " + candidates[0], candidates[1], StringComparison.Ordinal);
        }
        Assert.Matches("^1D100 = [0-9]+$", DiceConversion.Roll("1D100", random)![1]);
        foreach (var raw in new[] { "0d6", "1d0", "101d6", "1d10001", "d6", "2d", "2d6+3", "2x6", "２d6" })
            Assert.True(DiceConversion.Roll(raw, random) is null, raw);

        var k = new Keyboard();
        k.Type("3d20");
        k.Press(VirtualKeys.Convert);
        var shown = k.Host.View!.Candidates.ToList();
        Assert.Equal("3d20", shown[0], "打った英字の候補が先");
        var detail = shown.Single(c => c.StartsWith("3d20 = ", StringComparison.Ordinal));
        k.Press(VirtualKeys.Space);
        Assert.True(k.Host.View!.Candidates.Contains(detail), "候補を動かしても振り直さない");
    }
}
