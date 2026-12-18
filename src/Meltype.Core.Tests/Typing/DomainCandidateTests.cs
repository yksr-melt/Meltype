// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

/// <summary>変換エンジンが文節に分けた読みの全体が分野の辞書の語のとき、その語を Space の最初のページから選べる (#1870)。</summary>
public static class DomainCandidateTests
{
    private static Keyboard Start(string keys, bool last = false)
    {
        var k = new Keyboard(converter: new SplitConverter(new()
        {
            ["たかなしほしの"] = [new("たかなし", "小鳥遊"), new("ほしの", "星野")],
            ["せんたんきょだいしょう"] = [new("せんたん", "先端"), new("きょだい", "巨大"), new("しょう", "性")],
            ["えかく"] = [new("え", "絵"), new("かく", "描く")],
        }))
        { NumberKeysSelectCandidates = true, ConversionStartsAtLastClause = last };
        k.Type(keys + " ");
        return k;
    }

    [Fact]
    public static void WholeReadingCanBeChosenByNumber()
    {
        foreach (var last in new[] { false, true })
        {
            var k = Start("takanashihoshino", last);
            Assert.Equal("小鳥遊星野", k.Showing);
            var candidates = k.Host.View!.Candidates.ToList();
            var index = candidates.IndexOf("小鳥遊ホシノ");
            Assert.True(index is > 0 and < 9, string.Join(",", candidates));
            Assert.Equal(1, candidates.Count(c => c == "小鳥遊ホシノ"));
            k.Type((index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal("小鳥遊ホシノ", k.Host.Document);
        }
    }

    [Fact]
    public static void BrowsingBackRestoresOriginalClauses()
    {
        var k = Start("sentankyodaishou");
        var index = k.Host.View!.Candidates.ToList().IndexOf("先端巨大症");
        Assert.True(index > 0);
        k.Type(new string(' ', index));
        Assert.Equal("先端巨大症", k.Showing);
        for (var i = 0; i < index; i++) k.Press(VirtualKeys.Up);
        k.Press(VirtualKeys.Right);
        Assert.Equal("先端|巨大|性", string.Join("|", k.Host.View!.Clauses!));
    }

    [Fact]
    public static void EditingAnotherClauseOrResizingKeepsThatBoundary()
    {
        var k = Start("takanashihoshino");
        k.Press(VirtualKeys.Right);
        k.Press(VirtualKeys.Down);
        k.Press(VirtualKeys.Left);
        Assert.Equal(0, k.Host.View!.SelectedClause);
        Assert.True(!k.Host.View.Candidates.Contains("小鳥遊ホシノ"));

        var resized = Start("takanashihoshino");
        ShiftArrow(resized, VirtualKeys.Left);
        Assert.True(!resized.Host.View!.Candidates.Contains("小鳥遊ホシノ"));
    }

    [Fact]
    public static void StationDoesNotReplaceOrdinarySentence()
    {
        var k = Start("ekaku");
        Assert.Equal("絵描く", k.Showing);
        k.Type("\n");
        Assert.Equal("絵描く", k.Host.Document);
    }
}
