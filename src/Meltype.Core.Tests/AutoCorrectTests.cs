// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Composition.Utility;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Diagnostics;
using Meltype.Dictionary;
using Meltype.Conversion;
using Meltype.Conversion.Engines;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;
using Meltype.Libraries.Chars;
using Meltype.Notation;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

/// <summary>英語とも日本語とも読める語を、次の語に合わせて確定し直す。</summary>
public static class AutoCorrectTests
{
    [Fact]
    public static void AutoCorrect_JapaneseToEnglishAfterCommit()
    {
        // i を Space で変換して確定した後に、はっきり英語の語 (want) が続いたら「I 」に確定し直す。
        var k = new Keyboard();
        k.Type("i want ");
        Assert.Equal("I want ", k.Host.Document, string.Join("|", k.Host.Events));
    }
    [Fact]
    public static void AutoCorrect_NotToEnglishWithoutSpaceBetween()
    {
        // Enter で確定した日本語の語の後ろに英語の語を続けても、英語に確定し直さない (英語にすると、空白なしで前の語とつながる)
        foreach (var (typed, expected) in new[] { ("are\nON ", "あれON "), ("i\nwant ", "いwant "), ("sushi\nPR\n", "すしPR") })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Host.Document, typed.Replace("\n", "⏎"));
            Assert.True(!k.Host.Events.Any(e => e.StartsWith("bs:", StringComparison.Ordinal)), "消さない: " + string.Join(" ", k.Host.Events));
        }
        // Space で区切ったときは今までどおり直す
        var spaced = new Keyboard();
        spaced.Type("are ON ");
        Assert.Equal("are ON ", spaced.Host.Document);
    }
    [Fact]
    public static void AutoCorrect_KeepsSuruFormBeforeEnglish()
    {
        // site → して のあと英字 (PR) が続いても、する活用を英単語 site に確定し直さない。
        foreach (var (typed, expected) in new[]
        {
            ("sitePR\n", "してPR"),
            ("site PR\n", "して PR"), // Space で変換開始していた空白は残す
            ("sitaOK\n", "したOK"),
            ("pushsitePR\n", "pushしてPR"),
        })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Host.Document, typed.Trim());
        }
        // sushi など、する活用でない曖昧語は、後ろが英語なら今までどおり英語に直す。
        var sushi = new Keyboard();
        sushi.Type("sushi PR\n");
        Assert.Equal("sushi PR", sushi.Host.Document);
    }
    [Fact]
    public static void AutoCorrect_EnglishToJapaneseAfterCommit()
    {
        var k = new Keyboard();
        k.Host.PrecedingText = "I love ";
        k.Type("sushi ");
        Assert.Equal("sushi ", k.Host.Document, "前が英語なので英語で確定");
        k.Host.PrecedingText = null;
        k.Type("gasuki\n");
        Assert.Equal("すしがすき", k.Host.Document, "後ろに日本語が続いたので日本語に確定し直す");
    }
    [Fact]
    public static void AutoCorrect_KeepsEnglishWordInsideEnglishSentence()
    {
        // #265: 英文の中の普通の英単語 (Are you の you) は、後ろに日本語 (すし？) が続いても よう に確定し直さない。
        // (#258 の Are yoよう人間？ も、この確定し直しで起きていた)
        foreach (var (typed, expected) in new[] { ("Are you susi?\n", "Are you すし？"), ("Are you ningen?\n", "Are you にんげん？"), ("Are you susi\n", "Are you すし") })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Host.Document, typed);
            Assert.True(!k.Host.Events.Any(e => e.StartsWith("bs:", StringComparison.Ordinal) || e.StartsWith("replace", StringComparison.Ordinal)), "消さない: " + string.Join(" ", k.Host.Events));
        }
        // 先頭の you は今までどおり、後ろの日本語に合わせて直す
        var start = new Keyboard();
        start.Type("you ninaru\n");
        Assert.Equal("ようになる", start.Host.Document);
    }
    [Fact]
    public static void AutoCorrect_SendsReplacementTogetherWithNextText()
    {
        // #258: 確定し直し (消して すし を入れ直す) と、続けて確定する がすき を 1 回で送る
        // (別々に送ると、その間で文字の順番が入れ替わるアプリがある: Are yoよ人間う？)
        var k = new Keyboard();
        k.Host.PrecedingText = "I love ";
        k.Type("sushi ");
        k.Host.PrecedingText = null;
        k.Host.Events.Clear();
        k.Type("gasuki\n");
        Assert.Equal("すしがすき", k.Host.Document);
        var edits = k.Host.Events.Where(e => e.StartsWith("bs:", StringComparison.Ordinal) || e.StartsWith("text:", StringComparison.Ordinal)).ToList();
        Assert.Equal("bs:6 text:すしがすき", string.Join(" ", edits));
    }
    [Fact]
    public static void AutoCorrect_NotWhenHostCannotDelete()
    {
        // #124: 確定済みの文字を消せない入力欄 (Linux で周りの文字に対応していないアプリ) では確定し直さない (sushi が残って すし が足されないように)
        var k = new Keyboard();
        k.Host.CanDeleteBackward = false;
        k.Host.PrecedingText = "I love ";
        k.Type("sushi ");
        k.Host.PrecedingText = null;
        k.Type("gasuki\n");
        Assert.Equal("sushi がすき", k.Host.Document);
        Assert.True(!k.Host.Events.Any(e => e.StartsWith("bs:", StringComparison.Ordinal)), "消さない");
    }
    [Fact]
    public static void AutoCorrect_KeepsExplicitlyChosenLanguage()
    {
        // #124: F10 で英字にして確定した語 (sushi) は、後ろに日本語が続いても かな に確定し直さない
        var k = new Keyboard(languages: new LanguageMemory(null));
        k.Type("sushi");
        k.Press(VirtualKeys.F10);
        k.Type("\n");
        k.Type("tte\n");
        Assert.Equal("sushiって", k.Host.Document, string.Join("|", k.Host.Events));
    }
    [Fact]
    public static void AutoCorrect_KeepsEnglishWordThatIsNotJapanese()
    {
        // #121: issue を確定した後に たてた と続けても、issue を いっすえ に確定し直さない (いっすえ は日本語の語ではない)
        // #124: api の後の って で、api を あぴ にしない
        foreach (var (word, next, expected) in new[] { ("issue", "tateta", "issueたてた"), ("api", "tte", "apiって") })
        {
            var k = new Keyboard();
            k.Host.PrecedingText = "I love ";
            k.Type(word + "\n");
            k.Host.PrecedingText = null;
            k.Type(next + "\n");
            Assert.Equal(expected, k.Host.Document, string.Join("|", k.Host.Events));
        }
    }
    [Fact]
    public static void AutoCorrect_NotAfterCaretMoved()
    {
        var k = new Keyboard();
        k.Type("i ");
        k.Type("w");
        k.Click(); // 入力欄をクリックした
        k.Type("ant ");
        Assert.True(!k.Host.Events.Any(e => e.StartsWith("bs:", StringComparison.Ordinal)), "キャレットが動いたかもしれないので消さない");
    }
    [Fact]
    public static void AutoCorrect_NotWhenCaretMovedOnMac()
    {
        // 報告 (#137): 確定した後に別の場所をクリックしてから英語の語を確定すると、前の語ではなく
        // 「今のキャレットの前の文字」が消される。Mac はクリックを知らされない (ForgetLastCommit が呼ばれない) ので、
        // 消す前に「直前に確定した語が今のキャレットの位置にあるか」を入力欄に確かめる。
        var stays = new Keyboard();
        stays.Type("i ");
        stays.Press(VirtualKeys.Return);
        stays.Type("want ");
        Assert.True(stays.Host.Events.Any(e => e.StartsWith("bs:", StringComparison.Ordinal)), $"キャレットが前の語の後ろにあれば直す: {string.Join("|", stays.Host.Events)}");
        var k = new Keyboard();
        k.Type("i ");
        k.Press(VirtualKeys.Return);
        k.Host.PrecedingText = "ほかのところ"; // 確定した後で別の場所をクリックした (クリックを知らされない)
        k.Type("want ");
        Assert.True(!k.Host.Events.Any(e => e.StartsWith("bs:", StringComparison.Ordinal)), $"前の語が今のキャレットの位置に無いので消さない: {string.Join("|", k.Host.Events)}");
    }
    [Fact]
    public static void AutoCorrect_StillCorrectsWhenCaretStaysAtTheWord()
    {
        // Mac (入力欄の文字をその場で読める) でも、キャレットの直前に前の語があるなら今までどおり直す。
        var k = new Keyboard();
        k.Type("i want ");
        Assert.Equal("I want ", k.Host.Document, string.Join("|", k.Host.Events));
    }
    [Fact]
    public static void AutoCorrect_NotWhenUserChoseCandidate()
    {
        var k = new Keyboard();
        k.Type("i  "); // 2 回目の Space で候補を選び直した
        k.Type("want ");
        Assert.True(!k.Host.Events.Any(e => e.StartsWith("bs:", StringComparison.Ordinal)), "自分で選んだ変換は直さない");
    }
}
