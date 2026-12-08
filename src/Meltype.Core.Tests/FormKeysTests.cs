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

/// <summary>表示の形を選ぶキー (F6〜F10・無変換・ひらがな・半角/全角)。</summary>
public static class FormKeysTests
{
    [Fact]
    public static void SeparateKeyRoles_SpaceAlwaysOpensCandidates()
    {
        // #199: 設定「入力中のキーの役割を分ける」。英字で見えている語でも、Space で確定して空白を入れずに候補を開く
        // (英字を最初の候補に残し、ローマ字として読めれば日本語の候補も選べる)
        var k = new Keyboard { SeparateKeyRoles = true };
        k.Host.PrecedingText = "I want ";
        k.Type("made");
        Assert.Equal("made", k.Showing, "前が英語なので英字");
        k.Press(VirtualKeys.Space);
        Assert.Equal(0, k.Host.Output.Count, "確定しない");
        Assert.True(k.Host.View?.Converting == true, "候補を開く");
        Assert.Equal("made", k.Host.View!.Candidates[0]);
        Assert.True(k.Host.View!.Candidates.Contains("まで"), string.Join(" ", k.Host.View!.Candidates));
        k.Press(VirtualKeys.Return);
        Assert.Equal("made", k.Host.Document, "確定は Enter");

        // 設定が OFF なら今までどおり、英字で確定して空白を入れる
        var normal = new Keyboard();
        normal.Host.PrecedingText = "I want ";
        normal.Type("made ");
        Assert.Equal("made ", normal.Host.Document);
    }
    [Fact]
    public static void SeparateKeyRoles_ConvertNonConvertAndKanaKeys()
    {
        // 変換: 日本語を優先して変換する
        var k = new Keyboard { SeparateKeyRoles = true };
        k.Host.PrecedingText = "I want ";
        k.Type("made");
        k.Press(VirtualKeys.Convert);
        Assert.Equal("まで", k.Host.View!.Candidates[0], string.Join(" ", k.Host.View!.Candidates));

        // 無変換: 英字にする
        k = new Keyboard { SeparateKeyRoles = true };
        k.Type("kana");
        Assert.Equal("かな", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("kana", k.Showing);

        // ひらがな/カタカナ: 押すたびに ひらがな ⇔ カタカナ。英字からはまずひらがな
        k.Press(VirtualKeys.Kana);
        Assert.Equal("かな", k.Showing);
        k.Press(VirtualKeys.Kana);
        Assert.Equal("カナ", k.Showing);
        k.Press(VirtualKeys.Kana);
        Assert.Equal("かな", k.Showing);
        Assert.Equal(0, k.Host.Output.Count, "確定しない");
    }
    [Fact]
    public static void NonConvertCyclesKana_BeforeConversion()
    {
        // 未変換: 全角カタカナ → 半角カタカナ → ひらがな → 全角カタカナ
        var k = new Keyboard { SeparateKeyRoles = true, NonConvertCyclesKana = true };
        k.Type("kana");
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("カナ", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("ｶﾅ", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("かな", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("カナ", k.Showing);
        Assert.Equal(0, k.Host.Output.Count, "確定しない");
    }
    [Fact]
    public static void NonConvertCyclesKana_AfterConversion()
    {
        // 変換後: ひらがな → 全角カタカナ → 半角カタカナ → ひらがな
        var k = new Keyboard { SeparateKeyRoles = true, NonConvertCyclesKana = true };
        k.Type("made");
        k.Press(VirtualKeys.Convert);
        Assert.True(k.Host.View?.Converting == true, "変換中");
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("まで", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("マデ", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("ﾏﾃﾞ", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("まで", k.Showing);
    }
    [Fact]
    public static void NonConvertCyclesKana_StartsWithHiraganaWhenNotShownAsHiragana()
    {
        // 英字で見えているとき (ひらがなではないとき) は、まずひらがな。そのあとは輪の次へ
        var k = new Keyboard { SeparateKeyRoles = true, NonConvertCyclesKana = true };
        k.Type("camera");
        Assert.Equal("camera", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("かめら", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("カメラ", k.Showing);
    }
    [Fact]
    public static void NonConvertCyclesKana_DigitsDoNotPreventKatakana()
    {
        // 数字が混ざっていても、ひらがなが含まれていれば最初の無変換で全角カタカナにする
        var k = new Keyboard { SeparateKeyRoles = true, NonConvertCyclesKana = true };
        k.Type("123ka");
        Assert.Equal("123か", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("123カ", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("123ｶ", k.Showing);
    }
    [Fact]
    public static void NonConvertCyclesKana_WorksWithoutSeparateKeyRoles()
    {
        var k = new Keyboard { SeparateKeyRoles = false, NonConvertCyclesKana = true };
        k.Type("kana");
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("カナ", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("ｶﾅ", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("かな", k.Showing);
    }
    [Fact]
    public static void NonConvertCyclesKana_AfterHalfWidthKatakanaKeyReturnsToHiragana()
    {
        // F8 で半角カタカナにしたあとに押すと、輪の次のひらがなへ
        var k = new Keyboard { SeparateKeyRoles = true, NonConvertCyclesKana = true };
        k.Type("kana");
        k.Press(VirtualKeys.F8);
        Assert.Equal("ｶﾅ", k.Showing);
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("かな", k.Showing);
    }
    [Fact]
    public static void NonConvertCyclesKana_OffKeepsAlphanumeric()
    {
        // 「役割を分ける」だけ ON で循環が OFF なら、今までどおり無変換で英字にする
        var k = new Keyboard { SeparateKeyRoles = true };
        k.Type("kana");
        k.Press(VirtualKeys.NonConvert);
        Assert.Equal("kana", k.Showing);
    }
    [Fact]
    public static void FunctionKeyOnClauseIsLearned()
    {
        // 文節だけを F6 でかなにして確定したら、候補からかなを選んだのと同じく覚える
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history) { FunctionKeysAffectSelectedClause = true };
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        k.Press(VirtualKeys.F6);
        Assert.Equal("たんいを取る", string.Concat(k.Host.View!.Clauses!));
        k.Type("\n");
        var next = new Keyboard(history: history);
        next.Type("tanniwotoru ");
        Assert.Equal("たんいを取る", next.Showing, "かなにした文節を覚える");
    }
    [Fact]
    public static void EscOnClauseIsLearned()
    {
        // 設定「変換中の Esc は選んだ文節だけをかなに戻す」で戻して確定したのも、かなを選んだのと同じく覚える
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history) { EscRevertsSelectedClause = true };
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        k.Press(VirtualKeys.Escape);
        k.Type("\n");
        var next = new Keyboard(history: history);
        next.Type("tanniwotoru ");
        Assert.Equal("たんいを取る", next.Showing, "かなに戻した文節を覚える");
    }
    [Fact]
    public static void F10_CyclesLetterCase()
    {
        // #58 #61: F10 を続けて押すと ai → AI → Ai → ai
        var k = new Keyboard();
        k.Type("aiueo");
        Assert.Equal("あいうえお", k.Showing);
        var shown = new List<string?>();
        for (var i = 0; i < 4; i++)
        {
            k.Press(VirtualKeys.F10);
            shown.Add(k.Showing);
        }
        Assert.Equal("aiueo,AIUEO,Aiueo,aiueo", string.Join(",", shown));
        k.Press(VirtualKeys.F10);
        k.Press(VirtualKeys.Return);
        Assert.Equal("AIUEO", k.Host.Document);
    }
    [Fact]
    public static void F9_CyclesLetterCase_FullWidth()
    {
        var k = new Keyboard();
        k.Type("aiueo");
        k.Press(VirtualKeys.F9);
        Assert.Equal("ａｉｕｅｏ", k.Showing);
        k.Press(VirtualKeys.F9);
        Assert.Equal("ＡＩＵＥＯ", k.Showing);
        // F10 に切り替えたら打ったまま (小文字) から
        k.Press(VirtualKeys.F10);
        Assert.Equal("aiueo", k.Showing);
    }
    [Fact]
    public static void F10_OnEnglishWord_GoesStraightToUpperCase()
    {
        // 英単語と判定して英字で見せている語は、1 回目の F10 で大文字にする (押しても何も変わらないように見えないように)
        var k = new Keyboard();
        k.Type("hello");
        Assert.Equal("hello", k.Showing);
        k.Press(VirtualKeys.F10);
        Assert.Equal("HELLO", k.Showing);
        k.Press(VirtualKeys.F10);
        Assert.Equal("Hello", k.Showing);
        k.Press(VirtualKeys.F10);
        Assert.Equal("hello", k.Showing);
    }
    [Fact]
    public static void F10_CaseKeepsDigitsAndSymbols()
    {
        // 英字に数字・記号が混ざっていても、変わるのは英字だけ (api2.0 → API2.0 → Api2.0 → api2.0)
        var k = new Keyboard();
        k.Type("api2.0");
        var shown = new List<string?>();
        for (var i = 0; i < 3; i++)
        {
            k.Press(VirtualKeys.F10);
            shown.Add(k.Showing);
        }
        Assert.Equal("API2.0,Api2.0,api2.0", string.Join(",", shown));
    }
    [Fact]
    public static void F9F10_SwitchingResetsCase()
    {
        // F10 で大文字にした後に F9 (全角) にすると、打ったまま (小文字) から。F9 の大文字の後に F10 でも同じ
        var k = new Keyboard();
        k.Type("abc");
        k.Press(VirtualKeys.F10);
        Assert.Equal("ABC", k.Showing);
        k.Press(VirtualKeys.F9);
        Assert.Equal("ａｂｃ", k.Showing);
        k.Press(VirtualKeys.F9);
        Assert.Equal("ＡＢＣ", k.Showing);
        k.Press(VirtualKeys.F10);
        Assert.Equal("abc", k.Showing);
    }
    [Fact]
    public static void F10_CaseResetsAfterCommit()
    {
        var k = new Keyboard();
        k.Type("ai");
        k.Press(VirtualKeys.F10);
        k.Press(VirtualKeys.F10);
        k.Press(VirtualKeys.Return);
        k.Type("aiueo");
        k.Press(VirtualKeys.F10);
        Assert.Equal("aiueo", k.Showing);
    }
    [Fact]
    public static void HalfWidthBinding_ChoosesKanaOrAlphanumericFromTheDisplayedText()
    {
        foreach (var (raw, display, expected) in new[] {
            ("birudhingu", VirtualKeys.F7, "ﾋﾞﾙﾃﾞｨﾝｸﾞ"),
            ("123", VirtualKeys.F9, "123"),
            ("meltype", VirtualKeys.F9, "meltype"),
            ("soudesune.", VirtualKeys.F6, "ｿｳﾃﾞｽﾈ｡"),
        })
        {
            var k = new Keyboard { ControlKeyBindings = "O=HalfWidth" };
            k.Type(raw);
            k.Press(display);
            k.Key(VirtualKeys.LControl);
            k.Press('O');
            k.Key(VirtualKeys.LControl, up: true);
            Assert.Equal(expected, k.Showing, raw);
        }
    }
    [Fact]
    public static void ModeKeys_AfterMark_ShowTheTypedLetters()
    {
        // 記号の前の英字の F6〜F10 は、記号を打たずに F6〜F10 を押したときと同じ (後ろに記号の形を足した形)
        foreach (var (typed, mark, vk, shownMark) in new[]
        {
            ("kyouh", ",", VirtualKeys.F6, "、"),
            ("onegaishimsu", ",", VirtualKeys.F10, ","),
            ("sumimasn", ".", VirtualKeys.F9, "．"),
        })
        {
            var (marked, plain) = (new Keyboard(), new Keyboard());
            marked.Type(typed + mark);
            marked.Press(vk);
            plain.Type(typed);
            plain.Press(vk);
            Assert.Equal(plain.Showing + shownMark, marked.Showing, typed + mark + ": 表示");
            marked.Type("\n");
            plain.Type("\n");
            Assert.Equal(plain.Host.Document + shownMark, marked.Host.Document, typed + mark + ": 確定");
        }
    }
    [Fact]
    public static void HalfWidthKatakana_HandlesDakutenAndSmallKana()
    {
        Assert.Equal("ｶﾞｯﾂﾎﾟｰｽﾞ", CompositionText.ToHalfWidthKatakana("ガッツポーズ"));
        Assert.Equal("ｷｮｳ", CompositionText.ToHalfWidthKatakana("キョウ"));
    }
    [Fact]
    public static void FunctionKeys_ChangeDisplay()
    {
        var k = new Keyboard();
        k.Type("tesuto");
        k.Press(VirtualKeys.F7);
        Assert.Equal("テスト", k.Showing);
        k.Press(VirtualKeys.F10);
        Assert.Equal("tesuto", k.Showing);
        k.Press(VirtualKeys.OemAuto); // 半角/全角 で日本語⇔英字
        Assert.Equal("てすと", k.Showing);
    }
    [Fact]
    public static void FunctionKeys_TypingAfterCommits()
    {
        // F7 でカタカナにしたあと続けて打つと、カタカナを確定して新しく入力する (続きまでカタカナにしない)
        var k = new Keyboard();
        k.Type("tesuto");
        k.Press(VirtualKeys.F7);
        k.Type("desu");
        Assert.Equal("テスト", string.Concat(k.Host.Output));
        Assert.Equal("です", k.Showing);

        // F10 で大文字にしたあとも同じ (続きまで大文字にしない)
        k = new Keyboard();
        k.Type("tesuto");
        k.Press(VirtualKeys.F10);
        k.Press(VirtualKeys.F10);
        Assert.Equal("TESUTO", k.Showing);
        k.Type("desu");
        Assert.Equal("TESUTO", string.Concat(k.Host.Output));
        Assert.Equal("です", k.Showing);
    }
    [Fact]
    public static void F8_HalfWidthKatakana()
    {
        // Issue #74: F8 で半角カタカナ (Microsoft IME と同じ)。濁点・半濁点は ﾞ ﾟ に分ける
        var k = new Keyboard();
        k.Type("aiueo");
        k.Press(VirtualKeys.F8);
        Assert.Equal("ｱｲｳｴｵ", k.Showing);
        k.Press(VirtualKeys.Return);
        Assert.Equal("ｱｲｳｴｵ", k.Host.Document);

        k = new Keyboard();
        k.Type("gakkoupa-ri-");
        k.Press(VirtualKeys.F8);
        Assert.Equal("ｶﾞｯｺｳﾊﾟｰﾘｰ", k.Showing);
        k.Press(VirtualKeys.F6);
        Assert.Equal("がっこうぱーりー", k.Showing);

        // 変換中に押しても半角カタカナにする
        k = new Keyboard();
        k.Type("tesuto ");
        k.Press(VirtualKeys.F8);
        k.Press(VirtualKeys.Return);
        Assert.Equal("ﾃｽﾄ", k.Host.Document);
    }
}
