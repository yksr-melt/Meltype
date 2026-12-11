// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Input;

namespace Meltype.Tests;

public static class KanaInputTests
{
    private static TypingHarness.Keyboard Kana(bool manual = false) => new() { Kana = true, Manual = manual };

    [Fact]
    public static void KanaKeys_ProduceKana()
    {
        var k = Kana();
        k.TypeKanaKeys("tu");
        Assert.Equal("かな", k.Showing, "T = か, U = な");
        k.TypeKanaKeys("t@");
        Assert.Equal("かなが", k.Showing, "濁点は直前のかなに付く");
        k.Press(VirtualKeys.Back);
        Assert.Equal("かな", k.Showing, "BackSpace で が を 1 文字消す");
    }

    [Fact]
    public static void KanaKeys_ShiftGivesSmallKanaAndPunctuation()
    {
        var k = Kana();
        k.TypeKeys((0x45, true), (0x5A, true), (0xBC, true), (0xBE, true), (0x33, false), (0x33, true));
        Assert.Equal("ぃっ、。あぁ", k.Showing);
        k.TypeKeys((0xBC, false));
        Assert.Equal("ぃっ、。あぁね", k.Showing, "Shift なしの , は ね");
    }

    [Fact]
    public static void KanaInput_EnglishWordsAreShownAsEnglish()
    {
        var k = Kana();
        k.TypeKanaKeys("google");
        Assert.Equal("google", k.Showing, "打ったキーが英単語で、かなとしては日本語にならない");
        k.Type("\n");
        Assert.Equal("google", k.Host.Document);

        var japanese = Kana();
        japanese.TypeKanaKeys("byiaf");
        Assert.Equal("こんにちは", japanese.Showing);
    }

    [Fact]
    public static void KanaInput_ShiftOverlappingAKey_StaysKana()
    {
        // #135: にゅうりょく の ゅ (Shift+8) を打つ Shift が、前後のキー (に = I) に重なると、Shift+I が英字の I として残っていた (Iゅ雨力)。
        // かな入力で、Shift を押した英字 1 文字の後ろにかなが続くなら、かなの打ち間違い (Shift の押しすぎ)
        foreach (var keys in new[]
        {
            new[] { (0x49, true), (0x38, true), (0x34, false), (0x4C, false), (0x39, true), (0x48, false) },  // Shift+I ゅ う り ょ く
            new[] { (0x49, false), (0x38, true), (0x34, false), (0x4C, true), (0x39, true), (0x48, false) }, // に ゅ う Shift+L ょ く
        })
        {
            var k = Kana();
            k.TypeKeys(keys);
            Assert.Equal("にゅうりょく", k.Showing, string.Join(" ", keys.Select(x => (x.Item2 ? "Shift+" : "") + (char)x.Item1)));
        }
        // 大文字で始まる英単語 (Google) は今までどおり英字
        var word = Kana();
        word.TypeKeys((0x47, true), (0x4F, false), (0x4F, false), (0x47, false), (0x4C, false), (0x45, false));
        Assert.Equal("Google", word.Showing);
    }

    [Fact]
    public static void KanaInput_Punctuation_FollowsSetting()
    {
        // かな入力の 、 (Shift+ね) と 。 (Shift+る) も句読点の設定に合わせる
        var k = Kana();
        k.Punctuation = PunctuationStyle.FullWidthCommaPeriod;
        k.TypeKeys(KanaQualityTests.KeysFor("はい、はい。"));
        k.Type("\n");
        Assert.Equal("はい，はい．", k.Host.Document);
    }

    [Fact]
    public static void KanaInput_SpaceAroundEnglish()
    {
        // かな入力でも、確定した英単語の前後に半角スペースが入る
        var k = Kana();
        k.SpaceAroundEnglish = true;
        k.TypeKanaKeys("google");
        k.Type("\n");
        k.TypeKanaKeys("byiaf");
        k.Type("\n");
        Assert.Equal("google こんにちは", k.Host.Document);
    }

    [Fact]
    public static void KanaInput_ShiftSmallKana_IsNotCapitalLetter()
    {
        // っ (Shift+Z)・ぃ (Shift+E) は、大文字で打った英語ではない (たのしかった が たのしかZq になっていた)
        var k = Kana();
        k.TypeKeys(KanaQualityTests.KeysFor("たのしかった"));
        k.Type("\n");
        Assert.Equal("たのしかった", k.Host.Document);
    }

    [Fact]
    public static void KanaInput_EnglishAfterJapanese()
    {
        // 日本語のすぐ後ろの英単語も英字にする (きょうは + google が きららきりい になっていた)
        var k = Kana();
        k.TypeKeys(KanaQualityTests.KeysFor("きょうは"));
        k.TypeKanaKeys("google");
        k.TypeKeys(KanaQualityTests.KeysFor("でけんさく"));
        k.Type("\n");
        Assert.Equal("きょうはgoogleでけんさく", k.Host.Document);

        var after = Kana();
        after.Host.PrecedingText = "今日は";
        after.TypeKanaKeys("google");
        after.Type("\n");
        Assert.Equal("google", after.Host.Document, "確定済みの日本語の後ろ");
    }

    [Fact]
    public static void KanaInput_FollowsManual()
    {
        var manual = Kana(manual: true);
        manual.TypeKanaKeys("google");
        Assert.Equal("きららきりい", manual.Showing, "手動: 自動では英字にしない");
        Assert.True(manual.Host.View!.Hint.Contains("Tab → google"), manual.Host.View.Hint);

        var shift = Kana(manual: true);
        shift.TypeKanaKeys("Google");
        Assert.Equal("Google", shift.Showing, "Shift で打った大文字始まりは英語");
    }
}
