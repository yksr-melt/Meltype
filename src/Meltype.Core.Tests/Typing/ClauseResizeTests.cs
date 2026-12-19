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

/// <summary>Shift+←→ で文節の区切りを動かす。</summary>
public static class ClauseResizeTests
{
    [Fact]
    public static void TypedSymbols_StayAfterResizingClauses()
    {
        // 文節の区切りを変えて変換し直した文節でも、かなと一緒に打った記号は打ったときの文字のまま (変換エンジン・変換履歴が 、 を ・ にしても)。
        // 打った 、。 と記号は、いつもそれだけの文節 (文節を伸ばしても入らず、縮めた分は 、 の前に新しい文節を作る)
        var history = new ConversionHistory(null);
        history.Remember("、", "・");
        history.Remember("?", "⁉");
        var k = new Keyboard(history: history, converter: new SymbolChangingConverter(split: true));
        k.Type("watasiha,kyouha? ");
        Assert.Equal("私は|、|今日は|？", string.Join("|", k.Host.View!.Clauses!));
        ShiftArrow(k, VirtualKeys.Right);
        Assert.Equal("私は|、|今日は|？", string.Join("|", k.Host.View!.Clauses!), "、 は前の文節に入らない");
        k.Press(VirtualKeys.Right);
        ShiftArrow(k, VirtualKeys.Right);
        Assert.Equal("私は|、|今日は|？", string.Join("|", k.Host.View!.Clauses!), "、 は伸ばせない");
        k.Press(VirtualKeys.Right);
        ShiftArrow(k, VirtualKeys.Right);
        Assert.Equal("私は|、|今日は|？", string.Join("|", k.Host.View!.Clauses!), "？ は伸ばせない");
        k.Press(VirtualKeys.Left);
        k.Press(VirtualKeys.Left);
        ShiftArrow(k, VirtualKeys.Left);
        Assert.Equal("、", k.Host.View!.Clauses![2], "縮めた分は 、 の前の文節: " + string.Join("|", k.Host.View.Clauses));

        var end = new Keyboard(history: history, converter: new SymbolChangingConverter(split: true));
        end.Type("kyouha? ");
        ShiftArrow(end, VirtualKeys.Left);
        Assert.Equal("？", end.Host.View!.Clauses![^1], "区切りを変えて変換し直しても、かなと一緒に打った ？ は覚えた ⁉ にしない: " + string.Join("|", end.Host.View.Clauses));
    }
    [Fact]
    public static void Clauses_ShiftArrowResizes()
    {
        var k = new Keyboard();
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Left);
        Assert.Equal("単位|をとる", string.Join("|", k.Host.View!.Clauses!), "Shift+← で文節を 1 文字縮め、残りは次の文節へ");
        k.Press(VirtualKeys.Right);
        Assert.Equal("たんいを|とる", string.Join("|", k.Host.View.Clauses!), "Shift+→ で 1 文字伸ばす");
        k.Key(VirtualKeys.LShift, up: true);
        k.Type("\n");
        Assert.Equal("たんいをとる", k.Host.Output.Single());
    }
    [Fact]
    public static void Clauses_ShiftArrowKeepsOneCharacterClause()
    {
        var k = new Keyboard();
        k.Type("tanniwotoru ");
        ShiftArrow(k, VirtualKeys.Left);
        ShiftArrow(k, VirtualKeys.Left);
        ShiftArrow(k, VirtualKeys.Left);
        var clauses = string.Join("|", k.Host.View!.Clauses!);
        Assert.Equal(1, k.Host.View.Clauses![0].Length, clauses);
        ShiftArrow(k, VirtualKeys.Left);
        Assert.Equal(clauses, string.Join("|", k.Host.View.Clauses!), "1 文字の文節は縮めない");
    }
    [Fact]
    public static void Clauses_ShiftArrowResize_ExpandsWithWindowsCandidatesAgain()
    {
        // 区切りを変えた文節も、新しい読みで変換エンジンの候補の一覧を取り直す。
        var k = new Keyboard(moreCandidates: r => [r + "★"]);
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        Assert.True(k.Host.View!.Candidates.Contains("たんいを★"), string.Join(",", k.Host.View.Candidates));
        k.Press(VirtualKeys.Right);
        Assert.True(k.Host.View.Candidates.Contains("とる★"), string.Join(",", k.Host.View.Candidates));
        k.Press(VirtualKeys.Left);
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Right);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.True(k.Host.View.Candidates.Contains("たんいをと★"), "選んでいる文節: " + string.Join(",", k.Host.View.Candidates));
        k.Press(VirtualKeys.Right);
        Assert.True(k.Host.View.Candidates.Contains("る★"), "前に選んでいた次の文節: " + string.Join(",", k.Host.View.Candidates));
    }

    [Fact]
    public static void Clauses_ShiftArrowResize_KeepsMozcCandidatesOfTheResizedClauses()
    {
        // 区切りを変えた文節の候補の一覧にも、Mozc の 2 番目からの候補を出す。
        // Mozc は 読みだけで頼んだ をとる を を|とる の 2 文節に分けて答える
        var fake = new FakeMozc((_, reading) => reading switch
        {
            "たんいをとる" => "たんいを\x1f単位を\x1f担意を" + '\x1e' + "とる\x1f取る\x1f撮る",
            "たんい" => "たんい\x1f単位\x1f担意",
            "をとる" => "を\x1fを" + '\x1e' + "とる\x1f取る\x1f撮る",
            _ => reading + '\x1f' + reading,
        });
        using var mozc = new MozcConverter(fake);
        var k = new Keyboard(converter: mozc);
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        Assert.Equal("単位を|取る", string.Join("|", k.Host.View!.Clauses!));
        ShiftArrow(k, VirtualKeys.Left);
        Assert.True(k.Host.View.Candidates.Contains("担意"), "縮めた たんい: " + string.Join(",", k.Host.View.Candidates));
        k.Press(VirtualKeys.Right);
        Assert.True(k.Host.View.Candidates.Contains("を撮る"), "伸びた をとる: " + string.Join(",", k.Host.View.Candidates));
    }

    [Fact]
    public static void Clauses_ShiftArrowResize_KeepsTypedCandidatesOfTheNewClause()
    {
        // 英字と数字の区間 (c4d) を Shift+← で切って読み直した c4 も、文節を作るときと同じく打ったままの英字と全角の英字を候補にする。
        // 前は読みだけで変換し直した候補 (c4) しか無く、候補の一覧が出なかった
        var k = new Keyboard();
        k.Type("c4dde ");
        k.TypeKeys((VirtualKeys.Left, true));
        Assert.Equal("c4|っで", string.Join("|", k.Host.View!.Clauses!));
        Assert.Equal("c4,ｃ４", string.Join(",", k.Host.View.Candidates));
        k.Press(VirtualKeys.Down);
        k.Type("\n");
        Assert.Equal("ｃ４っで", k.Host.Output.Single());
        // 日本語の文節を読み直したときも、打ったままの英字の候補を足す (たんいを を縮めた たんい の文節に tanni・ｔａｎｎｉ)
        var japanese = new Keyboard();
        japanese.Type("tanniwotoru ");
        japanese.Press(VirtualKeys.Left);
        japanese.TypeKeys((VirtualKeys.Left, true));
        Assert.True(japanese.Host.View!.Candidates.Contains("tanni") && japanese.Host.View.Candidates.Contains("ｔａｎｎｉ"), string.Join(",", japanese.Host.View.Candidates));
    }
    private sealed class ContextRecordingConverter : TestConverter
    {
        private readonly FakeConverter _inner = new();
        public List<(string Hiragana, string? Before)> Converted { get; } = [];

        public override string? Convert(string hiragana, string? before)
        {
            Converted.Add((hiragana, before));
            return _inner.Convert(hiragana, before);
        }

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) => _inner.ConvertClauses(hiragana, before);
    }
    [Fact]
    public static void Clauses_ResizedClauseUsesClausesBeforeItAsContext()
    {
        // 区切りを動かして読みだけで変換し直す文節には、キャレットの前に続けて、変換ボックスの中でその文節より前にある文字も文脈にする
        var converter = new ContextRecordingConverter();
        var k = new Keyboard(converter: converter);
        k.Host.PrecedingText = "これは";
        k.Type("nihongowokaku ");
        Assert.Equal("日本語を|書く", string.Join("|", k.Host.View!.Clauses!));
        k.Press(VirtualKeys.Left);
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Left);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.Equal("日本語|をかく", string.Join("|", k.Host.View!.Clauses!));
        Assert.True(converter.Converted.Contains(("にほんご", "これは")), string.Join(",", converter.Converted));
        Assert.True(converter.Converted.Contains(("をかく", "これは日本語")), string.Join(",", converter.Converted));
    }
    [Fact]
    public static void Clauses_ShiftArrowResizesAcrossEnglish()
    {
        // 報告 (#144): 英語の文節が混ざると Shift+← → で区切りを動かせない (みー|thin|ぐ、disco|で)。
        // (mi-thingu は #153 の対応で最初から みーてぃんぐ と読むようになったので、英語の文節が残る例で確かめる)
        var k = new Keyboard();
        k.Type("konohoteldeyaru ");
        Assert.Equal("この|hotel|でやる", string.Join("|", k.Host.View!.Clauses!));
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Right);
        Assert.Equal("このほ|てl|でやる", string.Join("|", k.Host.View.Clauses!), "後ろの英語の文節は、打ったローマ字のかなで読み直して区切りを動かす");
        k.Press(VirtualKeys.Right);
        Assert.Equal("このほて|l|でやる", string.Join("|", k.Host.View.Clauses!));
        k.Key(VirtualKeys.LShift, up: true);

        k = new Keyboard();
        k.Type("konohoteldeyaru ");
        k.Press(VirtualKeys.Right);
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Left);
        Assert.Equal("この|ほて|lでやる", string.Join("|", k.Host.View!.Clauses!), "選んだ英語の文節も読み直して縮め、外れたかなは次の文節へ");
        k.Press(VirtualKeys.Left);
        Assert.Equal("この|ほ|てlでやる", string.Join("|", k.Host.View.Clauses!));
        k.Key(VirtualKeys.LShift, up: true);

        k = new Keyboard();
        k.Type("nihongoGithubde ");
        Assert.Equal("日本語|Github|で", string.Join("|", k.Host.View!.Clauses!));
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Left);
        Assert.Equal("にほん|ご|Github|で", string.Join("|", k.Host.View.Clauses!), "縮めて空いた分は、後ろの英語の文節を変えずに新しい文節にする");
        k.Press(VirtualKeys.Right);
        Assert.Equal("日本語|Github|で", string.Join("|", k.Host.View.Clauses!), "伸ばして戻す");
        k.Key(VirtualKeys.LShift, up: true);
    }
    // #2230
    [Fact]
    public static void ShiftArrowReadsTheSoundSplitByEnglishTogether()
    {
        // 報告: pond|足 (pondashi) の pond を縮めると ぽん|dあし になる。da の途中で英語と区切れていても、打ったとおりの だ に読み直す
        var k = new Keyboard();
        k.Type("pondaki ");
        Assert.Equal("pondあき", k.Host.View!.Candidates[0]);
        k.TypeKeys((VirtualKeys.Left, true));
        Assert.Equal("ぽん|だき", string.Join("|", k.Host.View.Clauses!), "縮める");
        k.TypeKeys((VirtualKeys.Right, true));
        Assert.Equal("ぽんだ|き", string.Join("|", k.Host.View.Clauses!), "縮めてから伸ばす");
        k.TypeKeys((VirtualKeys.Right, true));
        Assert.Equal("ぽんだき", string.Join("|", k.Host.View.Clauses!), "最後まで伸ばす");

        k = new Keyboard();
        k.Type("pondaki ");
        k.TypeKeys((VirtualKeys.Right, true));
        Assert.Equal("ぽんだ|き", string.Join("|", k.Host.View!.Clauses!), "初めから伸ばす");
    }
    [Fact]
    public static void Clauses_ShiftArrowKeepsEnglishWhenItCannotMove()
    {
        // 区切りを動かせないときは、選んだ英語の文節を日本語に読み直さない (日本語の文節と同じく何も変えない)
        var k = new Keyboard();
        k.Type("konohotel");
        k.Press(VirtualKeys.Convert);
        Assert.Equal("この|hotel", string.Join("|", k.Host.View!.Clauses!));
        k.Press(VirtualKeys.Right);
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Right);
        Assert.Equal("この|hotel", string.Join("|", k.Host.View.Clauses!), "最後の文節は伸ばせない");
        k.Key(VirtualKeys.LShift, up: true);

        k = new Keyboard();
        k.Type("konohotelXyz");
        k.Press(VirtualKeys.Convert);
        Assert.Equal("この|hotel|Xyz", string.Join("|", k.Host.View!.Clauses!));
        k.Press(VirtualKeys.Right);
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Right);
        Assert.Equal("この|hotel|Xyz", string.Join("|", k.Host.View.Clauses!), "次の文節がかなに読めないので伸ばせない");
        k.Key(VirtualKeys.LShift, up: true);
    }
    private sealed class MutableZenzaiConverter : IKanjiConverter
    {
        public bool Zenzai { get; set; }
        public IReadOnlyList<ConversionClause>? Convert(ConversionRequest request) => request.Hiragana switch
        {
            "きのうは" => [new("きのうは", "昨日は", Zenzai && request.Zenzai != ZenzaiUse.MozcOnly)],
            "きのう" => [new("きのう", "昨日", Zenzai && request.Zenzai != ZenzaiUse.MozcOnly)],
            "は" => [new("は", "は", Zenzai && request.Zenzai != ZenzaiUse.MozcOnly)],
            _ => null,
        };
        public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request) => Convert(request);
    }
    [Fact]
    public static void Clauses_ResizedClausesReflectCurrentZenzaiAttribution()
    {
        // 区切りを動かして変換し直した文節も、新しい読みの変換が Zenzai の答えなら注記と案内を出し、前の読みの Zenzai の答えは引き継がない
        var converter = new MutableZenzaiConverter { Zenzai = true };
        var k = new Keyboard(converter: converter);
        k.Type("kinouha ");
        Assert.Equal("昨日は", string.Join("|", k.Host.View!.Clauses!));
        Assert.Equal("Zenzai", k.Host.View.ContextHint);
        ShiftArrow(k, VirtualKeys.Left);
        Assert.Equal("昨日|は", string.Join("|", k.Host.View.Clauses!));
        Assert.Equal("Zenzai", k.Host.View.ContextHint);
        Assert.Equal(CandidateNote.Zenzai, k.Host.View.Notes?[k.Host.View.SelectedIndex] ?? CandidateNote.None);

        // Zenzai でない変換に変わった後は、前の区切りの Zenzai の答え (昨日) と同じ文字になっても Zenzai とは出さない
        converter.Zenzai = false;
        ShiftArrow(k, VirtualKeys.Right);
        Assert.Equal("昨日は", string.Join("|", k.Host.View.Clauses!));
        Assert.Null(k.Host.View.ContextHint);
        ShiftArrow(k, VirtualKeys.Left);
        Assert.Equal("昨日|は", string.Join("|", k.Host.View.Clauses!));
        Assert.Null(k.Host.View.ContextHint);
        Assert.True(k.Host.View.Notes?.Contains(CandidateNote.Zenzai) != true, "前の読みの Zenzai 注記を残さない");
    }
    [Fact]
    public static void Clauses_ResizingAcrossEnglishDoesNotConvertIntermediateReading()
    {
        var converter = new ContextRecordingConverter();
        var k = new Keyboard(converter: converter);
        k.Type("konohoteldeyaru ");
        converter.Converted.Clear();
        ShiftArrow(k, VirtualKeys.Right);
        Assert.Equal("このほ|てl|でやる", string.Join("|", k.Host.View!.Clauses!));
        Assert.True(!converter.Converted.Any(c => c.Hiragana == "ほてl"), string.Join(",", converter.Converted));
    }

    // #2012
    [Fact]
    public static void ShiftArrowResizesTheClause()
    {
        // 変換中に押した Shift を本体が使うと、フックが OS に届けないので、続く ← に Shift が付かず文節の選択になっていた
        var k = new Keyboard();
        k.Type("m3e4wotukau ");
        k.Press(VirtualKeys.Right);
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Left);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.Equal("m|3え4をつか|う", string.Join("|", k.Host.View!.Clauses!), "後ろの文節が縮む");
        Assert.Equal("", k.Host.Document, "確定しない");
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Right);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.Equal("m|3え4をつかう", string.Join("|", k.Host.View!.Clauses!), "伸ばす");
    }

    // #1737
    [Fact]
    public static void ShiftArrowResizesSelectedAlternative()
    {
        // Shift + ← → も、選んでいる案の文節に分けてから区切りを動かす
        var k = new Keyboard();
        k.Type("botto ");
        while (string.Concat(k.Host.View!.Clauses!) != "ぼっと") k.Type(" ");
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Left);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.Equal("ぼっ|と", string.Join("|", k.Host.View!.Clauses!));
    }
}
