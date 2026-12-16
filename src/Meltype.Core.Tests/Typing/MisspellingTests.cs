// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;

namespace Meltype.Tests;

public static class MisspellingTests
{
    [Fact]
    public static void Misspelling_IsSuggestedAndFixedWithTab()
    {
        var k = new TypingHarness.Keyboard();
        k.Type("buresureddo");
        Assert.Equal("ぶれすれっど", k.Showing);
        Assert.Equal("もしかして: ブレスレット　<Tab>で修正", k.Host.View!.Suggestion, "変換ボックスの「もしかして」の行");
        Assert.True(!k.Host.View.Hint.Contains("もしかして"), "案内の行には出さない");
        k.Press(VirtualKeys.Tab);
        Assert.Equal("ぶれすれっと", k.Showing, "Tab で正しい読みに直す");
        Assert.True(!k.Host.View!.Hint.Contains("もしかして"), "直した後は出ない");
        k.Type("\n");
        Assert.Equal("ぶれすれっと", k.Host.Document);
    }

    [Fact]
    public static void Misspelling_ListedPairsAndSpellingVariants()
    {
        foreach (var (typed, right) in new[]
        {
            ("shumire-shon", "シミュレーション"),
            ("komyunike-shon", null),
            ("kominyuke-shon", "コミュニケーション"),
            ("bure-suretto", "ブレスレット"),
            ("figiasuke-to", "フィギュア"),
            ("kyouhaiitenki", null),
            ("buresurettowokau", null),
        })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed);
            var suggestion = k.Host.View!.Suggestion ?? "";
            if (right is null) Assert.True(suggestion.Length == 0, $"{typed}: 誤りではない ({suggestion})");
            else Assert.True(suggestion.Contains($"もしかして: {right}"), $"{typed}: {suggestion}");
        }
    }

    [Fact]
    public static void Misspelling_KanaRules_SkipOtherWordsContainingTheWrongPart()
    {
        // 書き間違いは読みの部分一致で探すので、ちじむ・ちじま・とうる のような短い誤りは別の語 (知事向け・父島・本当うるさい) の中や、
        // 語の境目をまたいだ正しい文 (一個ずつ見せて・元同僚と話す) でも見つかる。辞書には、正しい文の読みに現れない形だけを書く
        foreach (var (typed, right) in new[]
        {
            ("chijimeru", "チヂメル"),
            ("chijimete", "チヂメテ"),
            ("sonotouri", "ソノトオリ"),
            ("yoteidouri", "ヨテイドオリ"),
            ("chijimuke", null),
            ("chichijima", null),
            ("ichijimensetsu", null),
            ("touzakashikoshi", null),
            ("hontouurusai", null),
            ("kentousuru", null),
            ("kourogijutsu", null),
            ("mitoushi", null),
            ("moyousuteki", null),
            // ひらがなで書いた正しい形は、濁点だけが違う綴りを探すのに使わない (ひとどおり と ひととおり は別の語)
            ("hitotoori", null),
            ("hitotoorikakuninshita", null),
            // 語の境目をまたいで誤りの読みになる正しい文
            ("ikkozutsumisete", null),
            ("motodouryoutohanasu", null),
            ("chijindesu", null),
            ("renaitouranai", null),
            ("ichioukiiro", null),
            ("sendenshinaitourenai", null),
            ("takakunattatouritegairu", null),
        })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed);
            var suggestion = k.Host.View!.Suggestion ?? "";
            if (right is null) Assert.True(suggestion.Length == 0, $"{typed}: 誤りではない ({suggestion})");
            else Assert.True(suggestion.Contains($"もしかして: {right}"), $"{typed}: {suggestion}");
        }
    }

    [Fact]
    public static void Misspelling_TabWhileConverting_Reconverts()
    {
        var k = new TypingHarness.Keyboard();
        k.Type("buresureddo ");
        Assert.True(k.Host.View!.Converting, "Space で変換中");
        Assert.True(k.Host.View.Suggestion?.Contains("もしかして: ブレスレット") == true, k.Host.View.Suggestion ?? "");
        k.Press(VirtualKeys.Tab);
        Assert.True(k.Host.View!.Converting, "直して変換し直す");
        Assert.Equal("ぶれすれっと", k.Showing);
    }
}
