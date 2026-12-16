// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;

namespace Meltype.Tests;

/// <summary>協力者のテストで報告された問題 (2026-09) と、自動判定を使わないとき (Manual)。</summary>
public static class FeedbackTests
{
    private static string Showing(string typed, string? before = null, bool manual = false)
    {
        var k = new TypingHarness.Keyboard { Manual = manual };
        k.Host.PrecedingText = before;
        k.Type(typed);
        return k.Showing ?? "";
    }

    [Fact]
    public static void Issue2463_EnglishMentionsCanBeTurnedOff()
    {
        // #2463: 設定「@ の後ろを英語にする」を OFF にすると、@ の後ろのローマ字も日本語に判定する (日本語の名前でメンションする LINE WORKS・Discord)
        foreach (var (typed, expected) in new[] { ("@tanakasan", "@たなかさん"), ("@kuraido", "@くらいど"), ("(@tanakasan)", "(@たなかさん)"), ("kyouha(@tanakasan", "きょうは(@たなかさん") })
        {
            var k = new TypingHarness.Keyboard();
            k.Settings.EnglishMentions = false;
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document.TrimEnd('\n'), typed);
        }
        // 既定 (ON) は今までどおり英字のまま。メールアドレスは OFF でも英字
        var off = new TypingHarness.Keyboard { SigilWords = false };
        off.Type("@kuraido\n");
        Assert.Equal("@kuraido", off.Host.Document.TrimEnd('\n'));
        var mail = new TypingHarness.Keyboard();
        mail.Settings.EnglishMentions = false;
        mail.Type("taro@example.com\n");
        Assert.Equal("taro@example.com", mail.Host.Document.TrimEnd('\n'));
    }
    [Fact]
    public static void SmallKana_WithXAndL()
    {
        Assert.Equal("ぁ", Showing("xa"));
        Assert.Equal("ぁ", Showing("la"));
        Assert.Equal("まぁ", Showing("mala"), "mala は英語ではなく まぁ");
    }

    [Fact]
    public static void Issue65_JapaneseWord_NotSplitByProperNounPrefix()
    {
        // Issue #65: anata を打っている途中で あnata (nata が固有名詞 Natalie の始まり) になっていた。
        // 日本語のすぐ後ろの区間は、固有名詞の始まりというだけでは英字にしない
        Assert.Equal("あなた", Showing("anata"));
        Assert.Equal("きょうはなた", Showing("kyouhanata"));
        // 入力の先頭の固有名詞の打ちかけ・大文字の名前は今までどおり英字
        Assert.Equal("Nata", Showing("Nata"));
    }

    [Fact]
    public static void Issue2651_ZenzModelNameStaysEnglish()
    {
        // モデル名 zenz が「ぜん」と打ちかけの子音に分かれていた。ぜんぜん は同じ綴りで始まっても日本語。
        Assert.Equal("zenz", Showing("zenz"));
        Assert.Equal("ぜんぜん", Showing("zenzenn"));
        TypingHarness.AssertCommitted(("zenz", "zenz"), ("zenzwotukau", "zenzをつかう"));
    }

    [Fact]
    public static void ShiftedSingleConsonant_StaysUppercase()
    {
        foreach (var c in "WRTYPSDGHKLZXVBNM")
        {
            Assert.Equal(c.ToString(), Showing(c.ToString()), $"Shift+{c}");
        }
        Assert.Equal("かW", Showing("kaW"));
    }

    [Fact]
    public static void Issue594_Shatsu_ConversionResizeAndEditingKeepTsu()
    {
        var k = new TypingHarness.Keyboard();
        k.Type("shatsu ");
        Assert.Equal("しゃつ", k.Showing, "Space で変換しても、しゃつ の読みを保つ");
        Assert.True(k.Host.View!.Candidates.Contains("シャツ"), "カタカナの候補も出る");
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Left);
        Assert.Equal("しゃ|つ", string.Join("|", k.Host.View.Clauses!));
        k.Press(VirtualKeys.Right);
        Assert.Equal("しゃつ", string.Join("|", k.Host.View.Clauses!));
        k.Key(VirtualKeys.LShift, up: true);
        k.Press(VirtualKeys.Return);
        Assert.Equal("しゃつ", k.Host.Document);

        k = new TypingHarness.Keyboard();
        k.Type("shatsu");
        k.Press(VirtualKeys.Back);
        Assert.Equal("しゃ", k.Showing, "BackSpace は、つ を1音で消す");
        k.Type("tsu");
        k.Press(VirtualKeys.F6);
        Assert.Equal("しゃつ", k.Showing, "打ち直してF6でひらがなにできる");
        k.Press(VirtualKeys.Return);
        Assert.Equal("しゃつ", k.Host.Document);
    }

    [Fact]
    public static void ShiftedSymbols_StartComposition()
    {
        Assert.Equal("！", Showing("!"));
        Assert.Equal("？", Showing("?"));
        Assert.Equal(":", Showing(":"));
        Assert.Equal("～", Showing("~"));
        Assert.Equal("!", Showing("!", before: "Hello"), "英文の後は半角");
    }

    [Fact]
    public static void TripleSlash_IsEllipsis()
    {
        // 報告 (Discord のリスト #4): /// を … にできるようにする。URL (file:///) はそのまま。
        // 入力欄の先頭の /// は /command と同じくそのままアプリへ渡す (#193)。設定で OFF にすれば … にできる。
        var k = new TypingHarness.Keyboard { SigilWords = false };
        k.Type("///");
        Assert.Equal("…", k.Showing);
        Assert.Equal("それで…", Showing("sorede///"));
        Assert.Equal("file:///", Showing("file:///"));
    }

    [Fact]
    public static void ShortParticles_AfterEnglishWord_AreJapanese()
    {
        foreach (var (typed, expected) in new[] { ("no", "の"), ("to", "と"), ("ga", "が") })
        {
            Assert.Equal(expected, Showing(typed, before: "GitHub"), $"GitHub + {typed}");
            Assert.Equal(expected, Showing(typed, before: "今日は GitHub "), $"今日は GitHub + {typed}");
        }
    }

    [Fact]
    public static void ShortWords_InEnglishSentence_AreEnglish()
    {
        Assert.Equal("to", Showing("to", before: "I want "));
        Assert.Equal("a", Showing("a", before: "this is "));
        Assert.Equal("is", Showing("is", before: "this "), "子音で終わる語は片側が英語なら英語");
    }

    [Fact]
    public static void Sushi_AfterEnglishSentence_IsEnglish()
    {
        Assert.Equal("sushi", Showing("sushi", before: "I like "), "英文の後");
    }

    [Fact]
    public static void Manual_OnlySuggests_TabAccepts()
    {
        var k = new TypingHarness.Keyboard { Manual = true };
        k.Type("google");
        Assert.Equal("ごおgぇ", k.Showing, "手動: 自動では英字にしない");
        Assert.Equal("Tab → google (英字に)", k.Host.View!.ContextHint, "手動の提案は固定の操作一覧と分けて返す");
        // 固定の操作ガイドを出さない OS・入力方式 (Settings.ShowsGuide) では、文脈の案内だけ
        Assert.Equal("Tab → google (英字に)" + (k.Settings.ShowsGuide ? "　Space 変換　←→ 文節　Enter 確定　F7 カタカナ　F10 英字" : ""), k.Host.View.Hint, "従来の案内は変えない");
        Assert.True(k.Host.View.Suggestion is null, "英字の提案は書き間違いの修正ではない");
        k.Press(VirtualKeys.Tab);
        Assert.Equal("google", k.Showing, "Tab で提案どおり英字");
        Assert.True(k.Host.View!.ContextHint is null, "提案を受け入れたら案内を消す");
        k.Type("\n");
        Assert.Equal("google", k.Host.Document);

        Assert.Equal("Google", Showing("Google", manual: true), "Shift で打った大文字始まりは手動でも英語");
    }
}
