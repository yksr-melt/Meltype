// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Conversion.Utility;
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

/// <summary>打っている間のキー (BackSpace・Enter・Space・Tab・Esc で戻した読み・確定・変換に進んだ範囲)。</summary>
public static class TypingKeysTests
{
    [Fact]
    public static void RomajiTable_SymbolsOverrideBuiltInReadings()
    {
        using var dir = new TempDirectory();
        dir.Write("romaji.txt", "; っ\n: ー\nz/ …\nz. ……\nz- ―\n");
        var env = TestSupport.Env(CompositionDetector.CreateDefault(dir.Path));
        foreach (var (keys, kana) in new[] { ("ka;ta", "かった"), ("ko:hi:", "こーひー"), ("z/", "…"), ("z.", "……"), ("z-", "―") })
        {
            var text = new Conversion.CompositionTextState();
            foreach (var c in keys) text = text.Append(c);
            Assert.Equal(kana, TypedText.Of(text, env).AllKana(final: true), keys);
        }
    }

    [Fact]
    public static void ShiftSpace_WhenIdle_TypesFullWidthSpace()
    {
        // #24: 何も打っていないときの Shift+Space は全角スペース (名前の間など)。Space だけなら今までどおり半角
        var k = new Keyboard();
        k.Type("tanaka\n");
        k.Host.PhysicalShift = true;
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Space);
        k.Key(VirtualKeys.LShift, up: true);
        k.Host.PhysicalShift = false;
        k.Type("tarou\n");
        Assert.Equal("たなか　たろう", k.Host.Document);
        Assert.True(!k.Captured, "全角スペースの後は横取りしない");
    }
    [Fact]
    public static void ShiftSpace_InDirectMode_IsNotFullWidth()
    {
        var k = new Keyboard(direct: true);
        k.Host.PhysicalShift = true;
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Space);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.True(!k.Host.Document.Contains('　'), "英数状態では全角スペースにしない");
    }
    [Fact]
    public static void Romaji_IsShownAsKanaAndCommittedWithEnter()
    {
        var k = new Keyboard();
        k.Type("konnnichiha");
        Assert.Equal("こんにちは", k.Showing, "未確定の間は変換ボックスにかなで表示");
        Assert.Equal(0, k.Host.Output.Count, "Enter まではテキストボックスに何も入らない");
        k.Type("\n");
        Assert.Equal("こんにちは", k.Host.Output.Single());
        Assert.True(k.Showing is null, "確定したら変換ボックスを閉じる");
        Assert.True(!k.Captured, "確定後はキーを横取りしない");
    }
    [Fact]
    public static void EscRevertedReading_TypedAfterKeptLaughter_IsTheSameAtEndAndAfterArrows()
    {
        // Space で笑いの w を残した読みの後ろに打った w は、前の w と合わせて っ にしない。End で末尾に戻しても、← → で戻しても同じ
        foreach (var (label, arrows) in new[] { ("End", new[] { VirtualKeys.End }), ("← →", new[] { VirtualKeys.Left, VirtualKeys.Right }) })
        {
            var k = new Keyboard { EscStepsBack = true };
            k.Type("warotaww ");
            k.Press(VirtualKeys.Escape);
            k.Press(VirtualKeys.F7);
            k.Press(VirtualKeys.Escape);
            foreach (var vk in arrows) k.Press(vk);
            k.Type("w\n");
            Assert.Equal("わろたwww", k.Host.Document, label);
        }
    }
    [Fact]
    public static void EscRevertedReading_CanBeEditedInTheMiddle()
    {
        // #972: Esc でひらがなに戻した読みは、← → でカーソルを動かして途中だけを打ち直せる
        var k = new Keyboard { EscStepsBack = true };
        k.Type("momijifariniikimasu");
        k.Press(VirtualKeys.F7);
        k.Press(VirtualKeys.Escape);
        Assert.Equal("もみじふぁりにいきます", k.Showing);
        for (var i = 0; i < 6; i++) k.Press(VirtualKeys.Left);
        Assert.Equal("もみじふぁりにいきます", k.Showing, "カーソルを動かしても読みは変わらない");
        Assert.Equal(6, k.Host.View!.CaretBack, "カーソルは「ふぁ」の後ろ");
        k.Press(VirtualKeys.Back);
        Assert.Equal("もみじりにいきます", k.Showing, "BackSpace はカーソルの前を消す");
        k.Type("ga");
        Assert.Equal("もみじがりにいきます", k.Showing, "カーソルの位置で消して打つ");
        Assert.Equal(6, k.Host.View!.CaretBack);
        k.Press(VirtualKeys.End);
        Assert.Equal(0, k.Host.View!.CaretBack, "End で末尾へ");
        k.Press(VirtualKeys.Home);
        k.Press(VirtualKeys.Delete);
        Assert.Equal("みじがりにいきます", k.Showing, "Delete はカーソルの後ろを消す");
        k.Type("\n");
        Assert.Equal("みじがりにいきます", k.Host.Document, "確定は直した読みのまま");
    }
    [Fact]
    public static void EscOnHiragana_ArrowsEditTheReadingAfterSkippingToRomaji()
    {
        var k = new Keyboard(live: true, converter: new SplitConverter(new()
        {
            ["こんにちは"] = [new("こんにちは", "こんにちは")],
        }))
        { EscStepsBack = true };
        k.Type("konnnichiha");
        Assert.Equal("こんにちは", k.Showing);
        k.Press(VirtualKeys.Escape);
        Assert.Equal("konnnichiha", k.Showing);
        k.Press(VirtualKeys.Left);
        Assert.Equal("こんにちは", k.Showing);
        Assert.Equal(1, k.Host.View!.CaretBack);
        k.Press(VirtualKeys.Back);
        k.Press(VirtualKeys.Back);
        k.Type("bann\n");
        Assert.Equal("こんばんは", k.Host.Document);
    }
    [Fact]
    public static void F10_LeftCommitsTheRomaji()
    {
        var k = new Keyboard { EscStepsBack = true };
        k.Type("konnnichiha");
        k.Press(VirtualKeys.F10);
        k.Press(VirtualKeys.Left);
        Assert.Equal("konnnichiha", k.Host.Document);
    }
    [Fact]
    public static void EscRevertedReading_KeepsPendingRomajiAtTheCaret()
    {
        // 打ちかけのローマ字があるまま確定しても、見えていた位置 (カーソル) に残す
        var k = new Keyboard { EscStepsBack = true };
        k.Type("momijifariniikimasu");
        k.Press(VirtualKeys.F7);
        k.Press(VirtualKeys.Escape);
        for (var i = 0; i < 6; i++) k.Press(VirtualKeys.Left);
        k.Type("k");
        Assert.Equal("もみじふぁkりにいきます", k.Showing);
        k.Type("\n");
        Assert.Equal("もみじふぁkりにいきます", k.Host.Document);
        // 打ちかけの n は、末尾で確定するときと同じく ん
        var n = new Keyboard { EscStepsBack = true };
        n.Type("momijifariniikimasu");
        n.Press(VirtualKeys.F7);
        n.Press(VirtualKeys.Escape);
        for (var i = 0; i < 6; i++) n.Press(VirtualKeys.Left);
        n.Type("n");
        Assert.Equal("もみじふぁんりにいきます", n.Showing);
        n.Type("\n");
        Assert.Equal("もみじふぁんりにいきます", n.Host.Document);
        // 途中に入ってから末尾に戻して打っても、同じ読みの続き (確定して新しく始めない)
        var end = new Keyboard { EscStepsBack = true };
        end.Type("kyou");
        end.Press(VirtualKeys.F7);
        end.Press(VirtualKeys.Escape);
        end.Press(VirtualKeys.Left);
        end.Press(VirtualKeys.End);
        end.Type("ha");
        Assert.Equal("", end.Host.Document, "確定しない");
        Assert.Equal("きょうは", end.Showing);
    }
    [Fact]
    public static void WindowsKey_CommitsBeforePassing()
    {
        // Windows キーは単独で離すとスタートメニューに移るので、押したときに確定する (Shift・Ctrl は確定しない)
        var k = new Keyboard();
        k.Type("kana");
        k.Key(VirtualKeys.LWin);
        Assert.Equal("かな", k.Host.Document);
        Assert.True(!k.Captured, "確定した");
    }
    [Fact]
    public static void Enter_CommitsWhatIsShown()
    {
        // 入力途中の子音 (bookoff の ff) で、表示 (booこっf) と確定 (bookoff) の区切りが違っていた
        foreach (var typed in new[] { "bookoff", "tabemas", "abacus", "tetr.i" })
        {
            var k = new Keyboard();
            k.Type(typed);
            var showing = k.Showing;
            k.Type("\n");
            Assert.Equal(showing, k.Host.Document, $"「{typed}」");
        }
    }
    [Fact]
    public static void Settled_ReadingIsKept_ByModeKeysAndContinuedTyping()
    {
        // Space で変換に進んだときの読み (笑いの w) は、F6〜F10 を押しても、続けて打っても戻らない
        var k = new Keyboard();
        k.Type("sushiww ");
        k.Press(VirtualKeys.F7);
        k.Type("\n");
        Assert.Equal("スシww", k.Host.Document, "F7");
        var continued = new Keyboard();
        continued.Settings.ContinueAfterConversion = true;
        continued.Type("sushiww desu \n");
        Assert.Equal("すしwwです", continued.Host.Document, "変換の後も続けて打つ");
    }
    [Fact]
    public static void Settled_EndingWithPendingConsonant_BackspaceKeepsTheShownSound()
    {
        // Space で変換に進んだ範囲が入力途中の子音で終わる (kan の n) と、続けて打った , と読んだ ん は範囲の中の n から始まる。
        // その , を BackSpace で消すと、範囲の後ろの単位の位置を範囲の終わりから数えて、打った要素の外を読んでいた
        foreach (var next in new[] { ",", "ka" })
        {
            var k = new Keyboard();
            k.Type("kan ");
            k.Press(VirtualKeys.Escape);
            k.Type(next + "\b");
            Assert.Equal("かん", k.Showing, next);
            k.Type("a\n");
            Assert.Equal("かな", k.Host.Document, next);
        }
    }
    [Fact]
    public static void Settled_Backspace_RemovesOneSoundOfTheSettledReading()
    {
        // Space で変換に進んだ範囲の中を BackSpace で消すと、その範囲の読みから 1 音消える。範囲の最後の入力途中の子音を消すと、残った打った文字を読み直す
        foreach (var (keys, after, expected) in new (string, int[], string)[]
        {
            ("sushiww ", [VirtualKeys.Escape, VirtualKeys.Back], "すしw"),
            ("kan ", [VirtualKeys.Escape, VirtualKeys.Back], "か"),
        })
        {
            var k = new Keyboard();
            k.Type(keys);
            foreach (var vk in after) k.Press(vk);
            k.Type("\n");
            Assert.Equal(expected, k.Host.Document.TrimEnd(' ', '\n'), keys + string.Join(",", after));
        }
    }
    [Fact]
    public static void Backspace_ThenRetype_RereadsRomaji()
    {
        // 報告: test の最後の t を消して u → 「てsう」になる。
        var k = new Keyboard();
        k.Type("test\bu");
        Assert.Equal("てす", k.Showing, "読めなかった s も次の文字と合わせて読み直す");
    }
    [Fact]
    public static void Backspace_RetypesTheRemainingRaw()
    {
        // BackSpace で消した後の状態は、残った原文を打ち直して作る (#1636)。消す量は見えている 1 音 (打ちかけの子音があればその 1 文字)
        foreach (var (keys, expected) in new[]
        {
            ("reibunn\b", "れいぶ"),     // 基本: 最後の 1 音 (ん)
            ("reibun\b", "れいぶ"),      // 打ちかけの n
            ("akya\b", "あ"),            // 2 文字で 1 音 (きゃ)
            ("akyak\b", "あきゃ"),       // 打ちかけの子音だけ消す
            ("matcha\b", "mat"),         // ちゃ を消す。残った mat は英単語
            ("ff\b", "f"),               // 後ろのキーで決めた っ は決め直す
            ("tttta\b", "ttt"),          // た を消す。残った ttt は子音だけなので英字
            ("attta\b", "あっt"),
            ("nk\b", "ん"),              // 後ろのキーで決めた ん も決め直す (打ちかけの n は確定される形で見せる)
            ("kyouhagoogle\b", "きょうはgoogl"), // 英語の区間は 1 文字
            ("/k\b", "・"),               // 打ち始めの / を ・ にした単位は残す (打ち直すと / になる)
            ("/kk\b", "/k"),              // /k と打ったときと同じ (打ちかけの子音が英語の区間なので / のまま)
            ("/\bka/", "か/"),                // 入力が空になったら、次の / は打ち始めの / ではない (かなの後ろの /)
        })
        {
            var k = new Keyboard();
            k.Type(keys);
            Assert.Equal(expected, k.Host.View?.Text, keys.Replace("\b", "⌫"));
        }
    }
    [Fact]
    public static void Space_AfterEnglishWord_InsertsSpace()
    {
        var k = new Keyboard(live: true);
        k.Type("kyouhagoogle ");
        Assert.Equal("今日はgoogle ", k.Host.Output.Single(), "英単語で終わっていれば、変換ではなく確定して空白");
        // 報告: ライブ変換を OFF にしても漢字になる。OFF なら見えているかなのまま確定する。
        k = new Keyboard();
        k.Type("kyouhagoogle ");
        Assert.Equal("きょうはgoogle ", k.Host.Output.Single(), "ライブ変換 OFF なら かなのまま");
    }
    [Fact]
    public static void Backspace_DeletesOneKanaAtATime()
    {
        var k = new Keyboard();
        k.Type("kyou\b");
        Assert.Equal("きょ", k.Showing, "ローマ字 1 文字ではなく、かな 1 音ずつ消える");
        k.Type("\b");
        Assert.True(k.Showing is null, "きょ も 1 回で消える");

        k.Type("kitte\b");
        Assert.Equal("kit", k.Showing);

        k = new Keyboard();
        k.Type("ky\b");
        Assert.Equal("k", k.Showing, "まだ音になっていない子音は 1 文字ずつ");

        k = new Keyboard();
        k.Type("google\b");
        Assert.Equal("googl", k.Showing, "英字は 1 文字ずつ");
    }
    [Fact]
    public static void FinalN_BecomesN_OnCommit()
    {
        var k = new Keyboard();
        k.Type("nihon\n");
        Assert.Equal("にほん", k.Host.Output.Single());
    }
    [Fact]
    public static void TypedNn_IsNotSplitBetweenJapaneseWords()
    {
        // 打った nn は ん。日本語の語のあいだで ん|な と読み直さない (issue #2526)。nnn は ん + n、英語の後ろの単位は読み直す。
        // 逆向き: n を 1 つだけ打った na は な (kaizenan = かいぜなん、kousinan = こうしなん)
        var expected = new Dictionary<string, string>
        {
            ["kaizennann"] = "かいぜんあん", ["kaizennannda"] = "かいぜんあんだ", ["sinnann"] = "しんあん",
            ["kaizennnann"] = "かいぜんなん", ["baconni"] = "baconに", ["kaizenan"] = "かいぜなん", ["kousinan"] = "こうしなん",
        };
        foreach (var (typed, kana) in expected)
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(kana, k.Showing, $"「{typed}」");
        }
    }
    [Fact]
    public static void Space_OnEnglish_CommitsWithSpace()
    {
        var k = new Keyboard();
        k.Type("hello world\n");
        Assert.Equal("hello |world", string.Join("|", k.Host.Output));
    }
    [Fact]
    public static void Space_OnEnglishEnding_CorrectsThePreviousCommitLikeEnter()
    {
        // 英語で終わる入力を Space で確定したときも、Enter と同じ確定の決まりを通す: 英語で確定した make を、後ろの日本語に合わせて まけ に確定し直す
        foreach (var commit in new[] { "\n", " " })
        {
            var k = new Keyboard(converter: new KyouhaConverter());
            k.Type("make kyouhahello" + commit);
            Assert.Equal("まけきょうはhello" + commit.Trim('\n'), k.Host.Document, commit);
        }
    }
    [Fact]
    public static void Backspace_EditsAndEscapeCancels()
    {
        var k = new Keyboard();
        k.Type("kak\b");
        Assert.Equal("か", k.Showing);
        k.Type("\b\b");
        Assert.True(k.Showing is null && !k.Captured, "空になったら閉じる");
        Assert.Empty(k.Host.Output);

        k.Type("abc");
        k.Press(VirtualKeys.Escape);
        Assert.True(k.Showing is null, "Esc で取り消し");
        Assert.Empty(k.Host.Output);
    }
    [Fact]
    public static void OtherKeys_CommitFirstThenPassThroughInOrder()
    {
        var k = new Keyboard();
        k.Type("kana");
        k.Press(VirtualKeys.Tab);
        Assert.Equal("text:かな|down:09", string.Join("|", k.Host.Events), "確定してから Tab を通す");
    }
    private static void ShiftTab(Keyboard k)
    {
        k.Host.PhysicalShift = true;
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Tab);
        k.Key(VirtualKeys.LShift, up: true);
        k.Host.PhysicalShift = false;
    }
    [Fact]
    public static void TabConversion_IsOnByDefault()
    {
        // #219: 設定「Tab で変換」は既定で ON
        Assert.True(new Meltype.Config.Settings().TabConversion, "既定で ON");
    }
    [Fact]
    public static void TabConversion_StartsConversionLikeSpace()
    {
        // #219: 設定 ON なら変換前の Tab で、Space と同じ表示・候補の変換が始まり、Tab はアプリに渡らない
        var space = new Keyboard();
        space.Type("kana ");
        var k = new Keyboard(tabConversion: true);
        k.Type("kana");
        k.Press(VirtualKeys.Tab);
        Assert.True(k.Host.View?.Converting == true, "変換が始まる");
        Assert.Equal(space.Showing, k.Showing);
        Assert.Equal(string.Join(",", space.Host.View!.Candidates), string.Join(",", k.Host.View!.Candidates));
        Assert.True(!k.Host.Events.Any(e => e == "down:09"), "Tab は渡さない: " + string.Join("|", k.Host.Events));
    }
    [Fact]
    public static void TabConversion_TabMovesToNextAndShiftTabToPreviousCandidate()
    {
        // #219: Tab で始めた変換の中では Tab が次の候補 (Space と同じ)、Shift+Tab が前の候補
        var space = new Keyboard();
        space.Type("kana  ");
        var k = new Keyboard(tabConversion: true);
        k.Type("kana");
        k.Press(VirtualKeys.Tab);
        var first = k.Showing;
        k.Press(VirtualKeys.Tab);
        Assert.Equal(space.Showing, k.Showing);
        Assert.True(k.Showing != first, "候補が変わる");
        ShiftTab(k);
        Assert.Equal(first, k.Showing, "前の候補に戻る");
    }
    [Fact]
    public static void TabConversion_EnterCommitsFirstCandidateWithoutPassingTab()
    {
        // #219: Tab で始めた変換は Enter で 1 番目の候補を確定し、Tab はアプリに渡らない
        var space = new Keyboard();
        space.Type("kana ");
        space.Press(VirtualKeys.Return);
        var k = new Keyboard(tabConversion: true);
        k.Type("kana");
        k.Press(VirtualKeys.Tab);
        k.Press(VirtualKeys.Return);
        Assert.Equal(space.Host.Document, k.Host.Document);
        Assert.True(!k.Host.Events.Any(e => e == "down:09"), string.Join("|", k.Host.Events));
    }
    [Fact]
    public static void TabConversion_TabInsideSpaceConversion_CommitsAndPassesTab()
    {
        // #219: Space で始めた変換の中の Tab は、今までどおり確定して Tab を渡す
        var off = new Keyboard();
        off.Type("kana ");
        off.Press(VirtualKeys.Tab);
        var k = new Keyboard(tabConversion: true);
        k.Type("kana ");
        k.Press(VirtualKeys.Tab);
        Assert.Equal(string.Join("|", off.Host.Events), string.Join("|", k.Host.Events));
        Assert.True(k.Host.Events.Contains("down:09"), string.Join("|", k.Host.Events));
    }
    [Fact]
    public static void TabConversion_EndingInEnglish_CommitsAndPassesTabWithoutSpace()
    {
        // #219: 英語で終わっているときは変換せず、確定して Tab を渡す (空白は入れない)
        var k = new Keyboard(tabConversion: true);
        k.Type("hello");
        k.Press(VirtualKeys.Tab);
        Assert.Equal("text:hello|down:09", string.Join("|", k.Host.Events));
    }
    [Fact]
    public static void TabConversion_PredictionTakesTabFirst()
    {
        // #219: 予測変換の候補が出ているときの Tab は、今までどおり予測を選ぶ
        var k = new Keyboard(predictor: new Predictor(new PhraseHistory(null), null, null), tabConversion: true);
        k.Type("kyou ");
        k.Press(VirtualKeys.Return);
        k.Type("kyo");
        k.Press(VirtualKeys.Tab);
        Assert.True(k.Host.View?.Converting != true, "変換にはならない");
        Assert.Equal("今日", k.Showing);
        Assert.Equal(0, k.Host.View!.SelectedPrediction);
    }
    [Fact]
    public static void TabConversion_MisspellingTakesTabFirst()
    {
        // #219: もしかしての提案が出ているときの Tab は、今までどおり書き間違いを直す
        var k = new Keyboard(tabConversion: true);
        k.Type("buresureddo");
        k.Press(VirtualKeys.Tab);
        Assert.Equal("ぶれすれっと", k.Showing);
        Assert.True(k.Host.View?.Converting != true, "変換にはならない");
        var converter = new SplitConverter(new Dictionary<string, ConversionClause[]>
        {
            ["ぶれすれっど"] = [new("ぶれす", "ブレス"), new("れっど", "レッド")],
            ["ぶれすれっと"] = [new("ぶれす", "ブレス"), new("れっと", "レット")],
        });
        k = new Keyboard(converter: converter);
        k.Type("buresureddo ");
        Assert.True(k.Host.View?.Suggestion?.Contains("ブレスレット") == true, "変換中に書き間違いの案内を出す");
        k.Press(VirtualKeys.Tab);
        Assert.True(k.Host.View?.Converting == true, "書き間違いを直して変換を続ける");
        Assert.Equal("ブレス|レット", string.Join("|", k.Host.View!.Clauses!));
        Assert.Equal(0, k.Host.View.SelectedClause, "先頭の文節を選ぶ");
    }
    [Fact]
    public static void TabConversion_EscThenTab_StartsConversionAgain()
    {
        // #219: Esc で変換を取り消してかなに戻ったあとの Tab は、また変換を始める
        var k = new Keyboard(tabConversion: true);
        k.Type("kana");
        k.Press(VirtualKeys.Tab);
        k.Press(VirtualKeys.Escape);
        Assert.True(k.Host.View?.Converting != true, "かなに戻る");
        k.Press(VirtualKeys.Tab);
        Assert.True(k.Host.View?.Converting == true, "再び変換が始まる");
        Assert.True(!k.Host.Events.Any(e => e == "down:09"), string.Join("|", k.Host.Events));
    }
    [Fact]
    public static void TabConversion_ShiftTabWithoutPrediction_CommitsAndPassesTab()
    {
        // #219: Shift+Tab は変換を始めず、今までどおり確定して通す
        var k = new Keyboard(tabConversion: true);
        k.Type("kana");
        ShiftTab(k);
        Assert.True(k.Host.View?.Converting != true, "変換にはならない");
        Assert.True(k.Host.Events.Contains("down:09"), string.Join("|", k.Host.Events));
    }
    [Fact]
    public static void ShiftArrow_KeepsShift()
    {
        var k = new Keyboard();
        k.Type("hello"); // 英字だけのときの矢印はキャレット移動 (日本語なら文節の選択になる)
        k.Key(VirtualKeys.LShift);
        k.Press(0x25); // ←
        k.Key(VirtualKeys.LShift, up: true);
        Assert.Equal("down:A0|text:hello|down:25", string.Join("|", k.Host.Events), "Shift を通し、確定してから Shift+← (範囲選択) を通す");
    }
    [Fact]
    public static void KeysBeforeCapture_AreNotSwallowed()
    {
        var k = new Keyboard();
        Assert.True(!k.Key(VirtualKeys.Space), "変換ボックスが無いときの Space は素通し");
        Assert.True(!k.Key(VirtualKeys.Tab), "Tab など文字を生まないキーは素通し");
        Assert.True(k.Key(0x31), "数字は変換ボックスに入る (数字だけなら半角のまま、Space で空白)");
    }
    [Fact]
    public static void SigilWord_AtStartPassesNameToTheApp()
    {
        // #193: AI エージェントの /command・$skill・@ファイル名 は、変換ボックスに溜めずに打つたびにアプリへ渡す (補完を選べるように)。
        foreach (var word in new[] { "/review", "$skill-name", "@src/app.ts", "/kensaku" })
        {
            // 先頭の / をそのまま渡すのはコードエディターのコードの中だけ (文章の入力欄では ・ にする)。
            var k = new Keyboard { Code = word[0] == '/' };
            k.Type(word);
            Assert.True(!k.Captured && k.Showing is null, $"{word}: 変換ボックスを開かない");
            Assert.Equal(0, k.Host.Output.Count, word);
            Assert.True(k.InSigilWord, $"{word}: 名前の途中");
        }
    }
    [Fact]
    public static void SigilWord_SpaceAfterNameReturnsToNormal()
    {
        // ターミナルの AI の入力行 (Claude Code の「> 」の後)
        var k = new Keyboard { Code = true };
        k.Type("> /review kyouha");
        Assert.Equal("きょうは", k.Showing);
        k.Press(VirtualKeys.Return);
        Assert.Equal("きょうは", k.Host.Output.Single());
        Assert.Equal("> /review きょうは", k.Host.Document, "/ と空白はアプリへ");
    }
    [Fact]
    public static void SigilWord_AfterCommittedEnglishWordAndSpace()
    {
        // ターミナルの AI の入力行で、google を Space で確定した (google + 空白) 後の /help も名前として通す。
        var k = new Keyboard { Code = true };
        k.Type("> google /help");
        Assert.Equal("google ", string.Concat(k.Host.Output));
        Assert.True(!k.Captured, "/help は変換ボックスに入れない");
        // Enter (送信・改行) の後の行の先頭も。
        k.Press(VirtualKeys.Return);
        k.Type("$deploy");
        Assert.True(!k.Captured && k.InSigilWord, "Enter の後の $deploy も通す");
    }
    [Fact]
    public static void SigilWord_NotAfterLetters()
    {
        // メールアドレスの @ (前が英字) は対象外。変換ボックスの中で打った @ もそのまま変換ボックスで扱う。
        var k = new Keyboard();
        k.Type("taro@example.com");
        Assert.True(k.Captured && k.Showing!.Contains('@'), "taro@ の @ は変換ボックスの中");
        Assert.True(!k.InSigilWord, "名前として扱わない");
        // 日本語を確定した直後 (空白なし) の / も対象外。
        k = new Keyboard();
        k.Type("kyouha\n/");
        Assert.True(k.Captured, "今日は/ の / は変換ボックスに入れる");
        // ホストが前の文字を教えてくれれば、それで決める (打ち始めでも前が英字なら対象外)。
        k = new Keyboard();
        k.Host.PrecedingText = "taro";
        k.Type("@");
        Assert.True(k.Captured, "前が taro なら @ は変換ボックスに入れる");
        k = new Keyboard { Code = true };
        k.Host.PrecedingText = "> ";
        k.Press(VirtualKeys.Left);
        k.Type("/");
        Assert.True(!k.Captured, "前の文字が空白と分かれば、キャレットを動かした後でも / を通す");
    }
    [Fact]
    public static void SigilWord_DirectModeDoesNotDetectRomaji()
    {
        // 英数状態でも、/ の後ろの名前はローマ字として判定しない (/kensaku を日本語にしない)。
        var k = new Keyboard(direct: true);
        k.Type("/kensaku");
        Assert.True(k.Direct, "英数状態のまま");
        Assert.True(!k.Captured && k.Host.Output.Count == 0, "打ったキーはそのままアプリへ");
    }
    [Fact]
    public static void SigilWord_SettingOff()
    {
        var k = new Keyboard { SigilWords = false };
        k.Type("/review");
        Assert.True(k.Captured, "OFF なら今までどおり変換ボックスに入れる");
    }
    [Fact]
    public static void CustomRomajiTable_PendingDisplayShowsTypedLetters()
    {
        // issue #979 レビュー: 打ちかけの表示が んg から ng に変わり、続けて打つと登録した読みになることを、
        // Core の変換ボックス (TypedText) で確かめる (Core の変更なので、どの OS でも同じ動き)。
        using var dir = new TempDirectory();
        dir.Write("romaji.txt", "ngh\tにゅう\n");
        var detector = CompositionDetector.CreateDefault(dir.Path);
        var text = new Conversion.CompositionTextState();
        var env = TestSupport.Env(detector);
        text = text.Append('n');
        Assert.Equal("n", TypedText.Of(text, env).Display(final: false), "n だけなら打ちかけのまま");
        text = text.Append('g');
        Assert.Equal("ng", TypedText.Of(text, env).Display(final: false), "表の綴りの打ちかけは んg ではなく ng と表示する");
        text = text.Append('h');
        Assert.Equal("にゅう", TypedText.Of(text, env).Display(final: false), "続けて打つと登録した読みになる");
        // 表を登録していない場合 (main 側の判定に従う)
        var plain = new Conversion.CompositionTextState();
        var plainEnv = TestSupport.Env(Detection.CompositionDetector.CreateDefault());
        foreach (var c in "ng") plain = plain.Append(c);
        // main の判定では、語頭の ng は表の有無に関係なく英字の ng として表示される (main だけの状態でも同じ結果を確認済み)。
        // 表の登録で変わるのは、続けて h を打ったときに にゅう になるかどうか。
        Assert.Equal("ng", TypedText.Of(plain, plainEnv).Display(final: false), "表が無いときの ng は main と同じ表示");
        plain = plain.Append('h');
        Assert.True(TypedText.Of(plain, plainEnv).Display(final: false) != "にゅう", "表が無ければ ngh は にゅう にならない");
    }

    [Fact]
    public static void CustomRomajiTable_FinalReadsPendingAsBuiltIn()
    {
        // 表の綴りの打ちかけ (ngh の ng) の後に記号を打ったら、続きを待たずに組み込みの読み (んg) にする (ConvertLenient の確定と同じ)
        using var dir = new TempDirectory();
        dir.Write("romaji.txt", "ngh\tにゅう\n");
        var env = TestSupport.Env(CompositionDetector.CreateDefault(dir.Path));
        var text = new Conversion.CompositionTextState();
        foreach (var c in "kang") text = text.Append(c);
        Assert.Equal("かng", TypedText.Of(text, env).AllKana(final: false));
        Assert.Equal("かんg", TypedText.Of(text, env).AllKana(final: true));
        text = text.Append('.');
        Assert.Equal("かんg。", TypedText.Of(text, env).AllKana(final: false));
    }

    [Fact]
    public static void Issue708_ShiftSpaceCanBeHalfWidth()
    {
        var k = new Keyboard { SpaceWidth = Meltype.Config.SpaceWidth.HalfWidth };
        k.Type("tanaka\n");
        k.Host.PhysicalShift = true;
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Space);
        k.Key(VirtualKeys.LShift, up: true);
        k.Host.PhysicalShift = false;
        k.Type("tarou\n");
        Assert.Equal("たなか たろう", k.Host.Document);
    }

    [Fact]
    public static void Issue1980_CommitIsWhatIsShown()
    {
        // 見えていたとおりに確定する (見えていたものと違う文字が入っていた: #677・#1980)
        foreach (var (typed, expected) in new[] { ("onegaishimsu", "おねがいしmす"), ("kantan", "かんたん"), ("githubnipushsuru", "GitHubにpushする") })
        {
            var k = new Keyboard();
            k.Type(typed);
            var front = SessionResult.ForFront(k.Host.View!, showGuide: true, numberKeysSelect: true).Text;
            k.Type("\n");
            Assert.Equal(expected, k.Host.Document, typed);
            Assert.Equal(k.Host.Document, front, $"見えていたとおりに確定 ({typed})");
        }
        // 英語と判定して英字で見せている所は、見えているとおりに確定する (inclu が いんこう で入っていた)
        foreach (var (typed, expected) in new[] { ("inclu", "inclu"), ("obsidi", "obsidi"), ("mainnipushsu", "mainにpushす") })
        {
            var k = new Keyboard();
            k.Type(typed);
            var front = SessionResult.ForFront(k.Host.View!, showGuide: true, numberKeysSelect: true).Text;
            k.Type("\n");
            Assert.Equal(expected, k.Host.Document, typed);
            Assert.Equal(k.Host.Document, front, $"見えていたとおりに確定 ({typed})");
        }
        // 打っている音の途中 (kyouh の h) は直さずに見せる (打った子音が表示から消えない)
        var typing = new Keyboard();
        typing.Type("kyouh");
        Assert.Equal("きょうh", SessionResult.ForFront(typing.Host.View!, showGuide: true, numberKeysSelect: true).Text, "打っている音の途中");
    }

    [Fact]
    public static void Issue676_EscStepsBackOneLevelAtATime()
    {
        var k = new Keyboard { EscStepsBack = true };
        k.Type("kyou");
        k.Press(VirtualKeys.F7);
        Assert.Equal("キョウ", k.Showing);
        k.Press(VirtualKeys.Escape);
        Assert.Equal("きょう", k.Showing, "1 回目: ひらがな");
        k.Press(VirtualKeys.Escape);
        Assert.Equal("kyou", k.Showing, "2 回目: 打ったローマ字");
        k.Press(VirtualKeys.Escape);
        Assert.True(string.IsNullOrEmpty(k.Showing), "3 回目: 消える: " + k.Showing);
        // 英字のまま見えている入力 (hello) は、かな (へっぉ) に変えず、そのまま全部消す
        var english = new Keyboard { EscStepsBack = true };
        english.Type("hello");
        Assert.Equal("hello", english.Showing);
        english.Press(VirtualKeys.Escape);
        Assert.True(string.IsNullOrEmpty(english.Showing), "英字は一段戻さず消える: " + english.Showing);
        var normal = new Keyboard();
        normal.Type("kyou");
        normal.Press(VirtualKeys.Escape);
        Assert.True(string.IsNullOrEmpty(normal.Showing), "OFF は今までどおり全部消す");
    }

    [Fact]
    public static void Issue72_CursorMovesIntoBrackets()
    {
        var k = new Keyboard { CursorIntoBrackets = true };
        k.Type("[]\n");
        Assert.Equal("「」", k.Host.Document);
        Assert.True(k.Host.Events.Contains("down:25"), "← を送って中に入る: " + string.Join(",", k.Host.Events));
        var normal = new Keyboard();
        normal.Type("[]\n");
        Assert.True(!normal.Host.Events.Contains("down:25"), "OFF は送らない");
    }

    [Fact]
    public static void Issue460_NumpadDirectInput()
    {
        // #460: 何も打っていないときのテンキーの数字・記号は、変換ボックスに入れず、半角でそのまま入れる
        var k = new Keyboard();
        k.Press(0x61); k.Press(0x6B); k.Press(0x62); k.Press(0x6E); k.Press(0x65);
        Assert.Equal("1+2.5", k.Host.Document, "何も打っていないとき");
        Assert.True(!k.Captured, "変換ボックスは出さない");

        // 入力中なら今までどおり変換ボックスに入れる
        k = new Keyboard();
        k.Type("ai");
        k.Press(0x61);
        Assert.Equal("あい1", k.Host.View?.Text, "入力中");
        Assert.Equal("", k.Host.Document);

        // 上の段の数字は、何も打っていないときも今までどおり変換ボックスに入る
        k = new Keyboard();
        k.Type("1");
        Assert.True(k.Captured, "上の段の数字");
    }

    [Fact]
    public static void Issue259_SpaceCanBeFullWidthByDefault()
    {
        var k = new Keyboard { SpaceWidth = Meltype.Config.SpaceWidth.FullWidth };
        k.Type("tanaka\n");
        k.Press(VirtualKeys.Space);
        k.Type("tarou\n");
        Assert.Equal("たなか　たろう", k.Host.Document, "Space が全角");
        k.Host.PhysicalShift = true;
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Space);
        k.Key(VirtualKeys.LShift, up: true);
        k.Host.PhysicalShift = false;
        Assert.Equal("たなか　たろう ", k.Host.Document, "Shift+Space が半角");
    }

    [Fact]
    public static void Issue677_EnterCommitsWhatTheFrontShows()
    {
        // 語末の n で終わる入力 (かn・かんたn) も、フロントに見せている形 (末尾の n を ん にして変換した形) のまま確定する
        foreach (var (typed, expected) in new[] { ("kan", "感"), ("kantan", "簡単") })
        {
            var shown = new Keyboard(live: true);
            shown.Type(typed);
            var front = SessionResult.ForFront(shown.Host.View!, showGuide: true, numberKeysSelect: true).Text;
            shown.Type("\n");
            Assert.Equal(expected, front, typed);
            Assert.Equal(front, shown.Host.Document, $"見えているとおりに確定 ({typed})");
        }
        var done = new Keyboard(live: true);
        done.Type("kantann\n");
        Assert.Equal("簡単", done.Host.Document, "nn まで打てば漢字");
    }

    [Fact]
    public static void Issue1636_BackspaceAfterADoubledConsonant_LeavesTheConsonant()
    {
        // #1636: ff (っf) の f・tch (っch) の ch を消したら、っ ではなく打ちかけの子音に戻す (残った原文を打ち直す)
        foreach (var (keys, expected) in new[]
        {
            ("ff\buronto\n", "ふろんと"),
            ("kk\bakkou\n", "かっこう"),
            ("tt\betoka\n", "てとか"),
            ("tch\b\ba\n", "た"),
            // っ に限らず、後ろのキーを見て決めた単位は、そのキーを消したら決め直す (nk の ん)
            ("nk\ba\n", "な"),
            ("kank\bi\n", "かに"),
            ("matcha\n", "まっちゃ"),
            // 子音の後ろまで打ってから消しても、残った原文を打ち直す (ttta + BackSpace + a が tta になっていた)
            ("kitte\b\b\n", "き"),
            ("kitte\b\n", "kit"),
            ("ttta\ba\n", "った"),
            ("tttta\ba\n", "っった"),
        })
        {
            var k = new Keyboard();
            k.Type(keys);
            Assert.Equal(expected, k.Host.Document, keys.Replace("\b", "⌫").Replace("\n", "⏎"));
        }
    }

    [Fact]
    public static void Issue338_ZArrowKeys()
    {
        // Issue #338: zh / zj / zk / zl は Microsoft IME と同じ矢印。z + 記号は今までどおり。zz の次の l (puzzle) は矢印にしない。
        AssertCommitted(
            ("zh", "←"), ("zj", "↓"), ("zk", "↑"), ("zl", "→"),
            ("z/", "・"), ("zu", "ず"), ("puzzle", "puzzle"));
    }

    [Fact]
    public static void Issue2013_ZArrowAfterKanaIsNotTypo()
    {
        // Issue #2013: かなの後ろの zl (→) を、確定のときに前のローマ字と合わせて打ち間違い (hogezo) として ぞ に直さない。
        // z + 母音 (hogezo) は今までどおり ぞ。
        AssertCommitted(
            ("hogezl", "ほげ→"), ("hogezlfuga", "ほげ→ふが"), ("hogezk", "ほげ↑"), ("truezlfalse", "true→false"),
            ("hogezo", "ほげぞ"));
    }

    [Fact]
    public static void Issue2704_UpperZIsLetter()
    {
        // Issue #2704: Shift で打った大文字の Z は英字。Z + hjkl・記号を矢印・記号にしない (Zjiku → Zじく)。小文字の z は今までどおり
        AssertCommitted(
            ("Zjiku", "Zじく"), ("Zh", "Zh"), ("Z.", "Z。"),
            ("zj", "↓"), ("z.", "…"), ("z>", "．"), (".", "。"));
    }

    [Fact]
    public static void Issue1008_ZSymbolsCanBeTurnedOff()
    {
        // Issue #1008: 設定 Settings.ZSymbols を OFF にすると、z はほかの英字と同じ (1000Hz. の z. を … にせず、ほかの英字の後ろと同じ 。 にする)
        foreach (var (typed, expected) in new[] { ("z.", "z。"), ("zh", "zh"), ("zkai", "zかい"), ("zu", "ず") })
        {
            var k = new Keyboard { ZSymbols = false };
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, typed);
        }
        var on = new Keyboard();
        on.Type("z.\n");
        Assert.Equal("…", on.Host.Document, "既定 (ON) は今までどおり");
    }

    [Fact]
    public static void EnterCommit_AllowsTheNextInput()
    {
        // Issue #255: 確定後に 2 回目の入力が止まる報告。変換ボックスでは次の入力も確定できる。
        var k = new TypingHarness.Keyboard();
        k.Type("aiueo\n");
        Assert.True(k.Showing is null, "1回目の確定後は未確定文字がない");
        k.Type("aiueo");
        Assert.Equal("あいうえお", k.Showing, "2回目も通常の入力になる");
        k.Press(VirtualKeys.Return);
        Assert.Equal("あいうえおあいうえお", k.Host.Document);
        Assert.Equal(2, k.Host.Output.Count, "各入力を1回ずつ確定する");
        Assert.True(k.Showing is null, "2回目も未確定文字を残さない");
    }


    [Fact]
    public static void LongComposition_CommitsAndAllowsTheNextInput()
    {
        // Issue #221: 100 文字を超える入力の報告。長い未確定文字も保持し、確定後に続けて入力できる。
        var k = new TypingHarness.Keyboard();
        var input = string.Concat(Enumerable.Repeat("aiueo", 30));
        var expected = string.Concat(Enumerable.Repeat("あいうえお", 30));
        k.Type(input);
        Assert.Equal(expected, k.Showing, "150文字を未確定のまま保持する");
        k.Press(VirtualKeys.Return);
        Assert.Equal(expected, k.Host.Document);
        Assert.True(k.Showing is null, "長い入力を確定する");
        k.Type("aiueo\n");
        Assert.Equal(expected + "あいうえお", k.Host.Document, "確定後も入力できる");
    }

}
