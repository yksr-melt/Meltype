// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Utility;
using Meltype.DevTools;
using Meltype.Input;

namespace Meltype.Tests;

/// <summary>打った英字の周波数と音名を相互に変換する (440hz → A4、C6 → 1046.50Hz)。</summary>
public static class PitchConversionTests
{
    [Theory]
    [InlineData("440hz", "A4")]
    [InlineData("880Hz", "A5")]
    [InlineData("1046.50Hz", "C6")]
    [InlineData("261.63hz", "C4")]
    [InlineData("450hz", "A4")] // 最も近い音名
    [InlineData("A4", "440Hz")]
    [InlineData("C6", "1046.50Hz")]
    [InlineData("c#4", "277.18Hz")]
    [InlineData("C♯4", "277.18Hz")]
    [InlineData("Db4", "277.18Hz")]
    [InlineData("D♭4", "277.18Hz")]
    [InlineData("C-1", "8.18Hz")]
    [InlineData("Ａ４", "440Hz")]
    [InlineData("４４０ｈｚ", "A4")]
    public static void ConvertsBetweenFrequencyAndNoteName(string raw, string expected) =>
        Assert.Equal(expected, PitchConversion.Candidate(raw));

    [Theory]
    [InlineData("0hz")] // 周波数が 0
    [InlineData("1hz")] // MIDI のノート番号の範囲 (C-1〜G9) の外
    [InlineData("G#9")]
    [InlineData("Cb-1")]
    [InlineData("H4")]
    [InlineData("A")]
    [InlineData("hz")]
    public static void IgnoresOtherInput(string raw) => Assert.Null(PitchConversion.Candidate(raw));

    [Fact]
    public static void AppendsAfterNormalCandidates()
    {
        foreach (var typed in new[] { "440hz", "a4" })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed);
            k.Press(VirtualKeys.Convert);
            var candidates = k.Host.View!.Candidates;
            Assert.True(candidates[0] != PitchConversion.Candidate(typed) && candidates.Contains(PitchConversion.Candidate(typed)), string.Join(" ", candidates));
        }
    }
}
