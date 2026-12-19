// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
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

/// <summary>見せる表記 (句読点・対になる記号・Markdown の記号・英語の前後の空白・固有名詞) を打鍵で確かめる。</summary>
public static class NotationTypingTests
{
    [Fact]
    public static void Brand_GitHubFromKana()
    {
        // #231: ぎっとはぶ・ギットハブ を変換すると GitHub が候補に出る
        foreach (var keys in new[] { "gittohabu ", "gittohabude " })
        {
            var k = new Keyboard();
            k.Type(keys);
            var candidates = k.Host.View!.Candidates;
            Assert.True(candidates.Any(c => c.StartsWith("GitHub", StringComparison.Ordinal)), keys + ": " + string.Join(" ", candidates));
        }
    }
    [Fact]
    public static void Symbols_ChosenFormIsUsedInJapanese()
    {
        // 設定「記号の形」で選んだ形は、日本語の中でその形にする。選んでいない記号は Meltype が決める
        foreach (var (typed, row, form, expected) in new[]
        {
            ("nihongo*", "*", "*", "にほんご*"), ("nihongo*", null, null, "にほんご＊"),
            ("3*4", "*", "*", "3*4"),
            ("kyou!", "!", "!", "きょう!"), ("kyou!", null, null, "きょう！"),
            ("nihongo&eigo", "&", "&", "にほんご&えいご"),
            ("nihongo{a}", "{}", "{}", "にほんご{あ}"), ("nihongo{a}", null, null, "にほんご｛あ｝"),
            // 対になる記号は、選んだ形なら英語を囲んでも半角にしない
            ("nihongo{test}", "{}", "｛｝", "にほんご｛test｝"),
            // Markdown の記号 (*太字*・`code`・見出しの #) は、全角を選んでいても半角
            ("nihongo*bold*", "*", "＊", "にほんご*bold*"), ("nihongo*", "*", "＊", "にほんご＊"),
            ("kore`code`desu", "`", "｀", "これ`code`です"), ("nihongo`", "`", "｀", "にほんご｀"),
            ("## midasi", "#", "＃", "## みだし"), ("nihongo#", "#", "＃", "にほんご＃"),
            // 英語の中の記号は打ったまま
            ("Hello!", "!", "！", "Hello!"),
        })
        {
            var k = new Keyboard();
            if (row is not null) k.Symbols[row] = form!;
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, $"{typed} ({row} → {form})");
        }
    }
    [Fact]
    public static void Symbols_QuoteFormsDistinguishOpenAndClose()
    {
        // 設定「記号の形」で開きと閉じの違う引用符を選んだら、同じ引用符を交互に開きと閉じにする
        foreach (var (typed, row, form, expected) in new[]
        {
            ("\"kyou\"", "\"\"", "“”", "“きょう”"), ("\"kyou\"", "\"\"", "〝〟", "〝きょう〟"), ("\"kyou\"", "\"\"", "””", "”きょう”"),
            ("\"a\"\"b\"", "\"\"", "“”", "“a”“b”"), ("\"hello\"toitta", "\"\"", "“”", "“hello”といった"),
            ("'kyou'", "''", "‘’", "‘きょう’"), ("don't", "''", "‘’", "don't"),
            // 英字に挟まれた ' はアポストロフィなので、引用符の組に数えない
            ("'it's'", "''", "‘’", "‘it's’"), ("'kyou'it's'asita'", "''", "‘’", "‘きょう’it's‘あした’"),
        })
        {
            var k = new Keyboard();
            k.Symbols[row] = form;
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, $"{typed} ({row} → {form})");
        }
        // 入力の前で開いたままの引用符は、入力の最初の引用符で閉じる
        var continued = new Keyboard();
        continued.Symbols["\"\""] = "“”";
        continued.Type("\"kyou\n\"toitta\n");
        Assert.Equal("“きょう”といった", continued.Host.Document);
        // 空の組の変換は、選んだ形を最初の候補にする
        var empty = new Keyboard();
        empty.Symbols["\"\""] = "“”";
        empty.Type("\"\" ");
        Assert.Equal("“”", empty.Host.View!.Candidates[0]);
        // 選択した文字を囲む候補も、選んだ形の開きと閉じで囲む
        foreach (var (form, expected) in new[] { ((string?)null, "\"今日\""), ("“”", "“今日”"), ("〝〟", "〝今日〟") })
        {
            var wrap = new Keyboard();
            if (form is not null) wrap.Symbols["\"\""] = form;
            wrap.Host.Selection = new ReconversionSelection("今日", "きょう");
            wrap.Type("\" ");
            Assert.Equal(expected, wrap.Host.View!.Candidates[0]);
        }
    }
    [Fact]
    public static void Slash_AsMiddleDot_WhenEnabled()
    {
        // #122: 設定「記号の形」で / に ・ を選んだら、かなの後ろの / は ・。英字・数字の後ろ・打ち始めは / のまま。自動なら今までどおり /
        foreach (var (typed, on, expected) in new[]
        {
            ("iron/masuku", true, "いろん・ますく"), ("iron/masuku", false, "いろん/ますく"),
            ("3/4", true, "3/4"), ("/help", true, "/help"), ("and/or", true, "and/or"),
        })
        {
            var k = new Keyboard { SigilWords = false }; // 先頭の /help は #193 でそのまま入力になるので切って比べる
            if (on) k.Symbols["/"] = "・";
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, $"{typed} ({(on ? "ON" : "OFF")})");
        }
    }
    [Fact]
    public static void Comma_AtEnd_DoesNotBreakFollowingInput()
    {
        // 報告: 読点を最後に打つと英数に固定される。
        var k = new Keyboard();
        k.Type("kyouha,\n");
        k.Type("konnnichiha\n");
        Assert.Equal("きょうは、|こんにちは", string.Join("|", k.Host.Output));
    }
    // Markdown の記号を確定したあとに本文を続けて打てる
    [Fact]
    public static void MarkdownMarker_ThenContent()
    {
        var k = new Keyboard();
        k.Type("# hello ");
        Assert.Equal("# hello ", k.Host.Document);
    }
    [Fact]
    public static void PairedSymbols_OpenerAndCloserHaveTheSameWidth()
    {
        // #2221: 英語の後ろの開きの引用符が半角なら、日本語の後ろの閉じも半角。#2296: 入れ子の括弧は、外側どうし・内側どうしを組にする
        AssertCommitted(("printf(\"nihongo\")", "printf(\"にほんご\")"), ("printf('nihongo')", "printf('にほんご')"), ("printf(\"hello\")", "printf(\"hello\")"),
            ("{a{nihon}b}", "{a{にほん}b}"), ("{nihon{a}b}", "{にほん{a}b}"),
            // 日本語だけの中の記号は全角のまま
            ("{{nihon}a}", "｛｛にほん｝あ｝"), ("[kyou]", "「きょう」"), ("don't", "don't"),
            // 引用符は、日本語だけの中でも括弧の ( ) と同じく打った半角のまま
            ("\"kyou\"", "\"きょう\""), ("'kyou'", "'きょう'"), ("kare\"kyou\"toitta", "かれ\"きょう\"といった"),
            // 英字に挟まれた ' (it's) はアポストロフィなので組に数えず、外側の ' どうしを英語のそばの組として半角にする
            ("kyouha'it's'desu", "きょうは'it's'です"));
    }
    [Fact]
    public static void PairedSymbols_ConversionKeepsThePairInTheSameForm()
    {
        // 変換は記号でなく中の語から選び、記号の形を選び直したら対の相手も同じ形にする (＂今日" にしない)
        var k = new Keyboard();
        k.Type("\"kyou\" ");
        Assert.Equal("今日", k.Host.View!.Candidates[0]);
        k.Press(VirtualKeys.Left);
        k.Press(VirtualKeys.Down);
        k.Press(VirtualKeys.Return);
        Assert.Equal("＂今日＂", k.Host.Document);
        // 中が空の組のすぐ後ろが英語なら、組ごと半角
        AssertCommitted(("''Go", "''Go"), ("kyou(Go!)", "きょう(Go!)"));
        foreach (var (typed, resize, committed) in new[]
                 {
                     // 区切りを動かしても (Shift+→)、記号の文節とはつなげない
                     ("[kyou] ", true, "「今日」"),
                     // 変換しても、英語を囲む記号の間の記号は打っている間と同じ半角
                     ("kyou(Go!) ", false, "今日(Go!)"),
                 })
        {
            var keyboard = new Keyboard();
            keyboard.Type(typed);
            if (resize) keyboard.TypeKeys((VirtualKeys.Right, true));
            keyboard.Press(VirtualKeys.Return);
            Assert.Equal(committed, keyboard.Host.Document, typed);
        }
    }
    [Fact]
    public static void RepeatedPeriods_OfferOneJapaneseStopPerKey()
    {
        // #2698: 続けた , も打ったまま入り (,,,, が .... になっていた)、打った数の読点を候補に出す
        foreach (var (mark, count, style, punctuation) in new[] { ('.', 3, PunctuationStyle.Japanese, '。'), ('.', 4, PunctuationStyle.Japanese, '。'), ('.', 6, PunctuationStyle.Japanese, '。'), ('.', 4, PunctuationStyle.FullWidthCommaPeriod, '．'), (',', 3, PunctuationStyle.Japanese, '、'), (',', 4, PunctuationStyle.Japanese, '、'), (',', 4, PunctuationStyle.FullWidthCommaPeriod, '，') })
        {
            var raw = new string(mark, count);
            var expected = new string(punctuation, count);
            var typed = new Keyboard { Punctuation = style };
            typed.Type(raw + "\n");
            Assert.Equal(raw, typed.Host.Document);
            var keyboard = new Keyboard { Punctuation = style };
            keyboard.Type(raw + " ");
            var candidates = keyboard.Host.View!.Candidates;
            Assert.True(candidates.Contains(raw) && candidates.Contains(expected), string.Join(", ", candidates));
            keyboard.SelectCandidate(candidates.ToList().IndexOf(expected));
            keyboard.Type("\n");
            Assert.Equal(expected, keyboard.Host.Document);
        }
    }
    [Fact]
    public static void Laughter_IsShownAsWWhileTyping()
    {
        // 打っている途中も、確定と同じく笑いの w で見せる (くさっっw と見せて、確定で くさwww になっていた: #2101)
        var k = new Keyboard();
        k.Type("kusawww");
        Assert.Equal("くさwww", SessionResult.ForFront(k.Host.View!, showGuide: true, numberKeysSelect: true).Text, "打っている途中");
        k.Type("\n");
        Assert.Equal("くさwww", k.Host.Document);
        // w の後ろに母音を打てば っ (wwa = っわ)
        var sokuon = new Keyboard();
        sokuon.Type("kawwa");
        Assert.Equal("かっわ", sokuon.Showing);
    }
    [Fact]
    public static void CommaAfterDigit_IsTouten_UnlessDigitFollows()
    {
        // x64,arm64 の , は読点 (x64、arm64)。1,000 の , は桁区切りのまま。
        AssertCommitted(("x64,arm64", "x64、arm64"), ("1,000en", "1,000えん"), ("10,000", "10,000"));
    }
    [Fact]
    public static void CommaAfterDigit_AtEnd_IsTouten()
    {
        // #1989: 100, は打ち終わっても , のままだった
        AssertCommitted(("100,", "100、"), ("1,000,", "1,000、"), ("1.5,", "1.5、"), ("x64,", "x64、"), ("10:00,", "10:00、"), ("kyouha100,", "きょうは100、"));
        // 小数点と、数字の間の記号は打ったまま
        AssertCommitted(("100.", "100."), ("1.5", "1.5"), ("10:00", "10:00"), ("1/2,", "1/2、"), ("1,-", "1、-"));
        var space = new Keyboard();
        space.Type("100, \n");
        Assert.Equal("100、", space.Host.Document, "Space");
        var setting = new Keyboard { Punctuation = Meltype.Config.PunctuationStyle.FullWidthCommaPeriod };
        setting.Type("100,\n");
        Assert.Equal("100，", setting.Host.Document, "設定の句読点");
        // 英文の続きと、確定した数字の続きは半角
        foreach (var (before, keys, expected) in new[] { ("I want ", "2020,\n", "2020,"), ("I want ", "2020, ", "2020, "), ("I want ", "x64,\n", "x64,"), ("1", ",000\n", ",000") })
        {
            var k = new Keyboard();
            k.Host.PrecedingText = before;
            k.Type(keys);
            Assert.Equal(expected, k.Host.Document, before + keys);
        }
    }
    [Fact]
    public static void Marks_AfterBackspace_AreReadAsIfRetyped()
    {
        // 後ろの文字を消したら、, . は残った文字を打ち直したのと同じになる
        foreach (var (typed, retyped) in new[] { (",,,\b", ",,"), ("...\b", ".."), ("x64,ka\b", "x64,"), ("google.a\b", "google."), ("google.1\b", "google.") })
        {
            var (erased, fresh) = (new Keyboard(), new Keyboard());
            erased.Type(typed);
            fresh.Type(retyped);
            Assert.Equal(fresh.Showing, erased.Showing, typed + ": 表示");
            erased.Type("\n");
            fresh.Type("\n");
            Assert.Equal(fresh.Host.Document, erased.Host.Document, typed + ": 確定");
        }
    }
    [Fact]
    public static void LettersBeforeMark_AfterBackspace_AreReadAsIfRetyped()
    {
        // 記号を消したら、記号の前の英字も、記号を打たずに打ち直したのと同じになる
        foreach (var (typed, retyped) in new[] { ("onegaishimsu,\b\b", "onegaishim"), ("kyouh,\b", "kyouh") })
        {
            var (erased, fresh) = (new Keyboard(), new Keyboard());
            erased.Type(typed);
            fresh.Type(retyped);
            Assert.Equal(fresh.Showing, erased.Showing, typed + ": 表示");
            erased.Type("\n");
            fresh.Type("\n");
            Assert.Equal(fresh.Host.Document, erased.Host.Document, typed + ": 確定");
        }
    }
    [Fact]
    public static void Laughter_IsKept_WhenArrowStartsClauseSelection()
    {
        // 矢印で文節の選択に入っても、表示と同じく最後の ww は笑いの w のまま (っw にしない)
        var k = new Keyboard();
        k.Type("sushiww");
        var shown = k.Showing;
        k.Press(VirtualKeys.Right);
        k.Type("\n");
        Assert.Equal("すしww", shown, "表示");
        Assert.Equal("すしww", k.Host.Document, "確定");
    }
    [Fact]
    public static void Punctuation_FollowsSetting()
    {
        // 句読点の設定 (Microsoft IME と同じ 4 通り)。数字の間の . , (1.5、1,000) は半角のまま。
        foreach (var (style, expected) in new[]
        {
            (Meltype.Config.PunctuationStyle.Japanese, "はい、そうです。1.5と1,000"),
            (Meltype.Config.PunctuationStyle.FullWidthCommaPeriod, "はい，そうです．1.5と1,000"),
            (Meltype.Config.PunctuationStyle.FullWidthCommaKuten, "はい，そうです。1.5と1,000"),
            (Meltype.Config.PunctuationStyle.ToutenFullWidthPeriod, "はい、そうです．1.5と1,000"),
        })
        {
            var k = new Keyboard { Punctuation = style };
            k.Type("hai,soudesu.1.5to1,000\n");
            Assert.Equal(expected, k.Host.Document, style.ToString());
        }
    }
    [Fact]
    public static void Punctuation_CommaAfterDigit_FollowsSetting()
    {
        // x64,arm64 の , も設定の読点にする
        var k = new Keyboard { Punctuation = Meltype.Config.PunctuationStyle.FullWidthCommaPeriod };
        k.Type("x64,arm64\n");
        Assert.Equal("x64，arm64", k.Host.Document);
    }
    /// <summary>読みの 、。 はそのまま、，． は半角の , . にして返す変換エンジン (半角の , . を確定して覚えた Mozc の代わり)。</summary>
    private sealed class PunctuationEchoConverter : TestConverter
    {
        private static readonly ImmutableArray<(string Kana, string Text)> Words = [("わたしは", "私は"), ("りんご", "林檎"), ("3こ", "3個")];

        public List<string> Received { get; } = [];

        public override string? Convert(string hiragana, string? before)
        {
            Received.Add(hiragana);
            return Map(hiragana);
        }

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before)
        {
            Received.Add(hiragana);
            return [new(hiragana, Map(hiragana))];
        }

        private static string Map(string reading)
        {
            foreach (var (kana, text) in Words) reading = reading.Replace(kana, text, StringComparison.Ordinal);
            return reading.Replace('，', ',').Replace('．', '.');
        }
    }
    [Fact]
    public static void Punctuation_SettingReachesConvertedText()
    {
        // #498: 設定の句読点が、Space の変換・ライブ変換のどちらでも変換結果に出る
        foreach (var (style, expected) in new[]
        {
            (Meltype.Config.PunctuationStyle.Japanese, "私は、林檎、3個。"),
            (Meltype.Config.PunctuationStyle.FullWidthCommaPeriod, "私は，林檎，3個．"),
            (Meltype.Config.PunctuationStyle.FullWidthCommaKuten, "私は，林檎，3個。"),
            (Meltype.Config.PunctuationStyle.ToutenFullWidthPeriod, "私は、林檎、3個．"),
        })
        {
            var name = style.ToString();
            var converter = new PunctuationEchoConverter();
            var k = new Keyboard(converter: converter) { Punctuation = style };
            k.Type("watasiha,ringo,3ko. ");
            Assert.Equal(expected, k.Showing, name + ": Space で変換");
            k.Type("\n");
            Assert.Equal(expected, k.Host.Output.Single(), name + ": 変換して確定");
            Assert.True(converter.Received.All(r => !r.Contains('，') && !r.Contains('．')), name + ": 変換エンジンには 、。 で渡す: " + string.Join(" / ", converter.Received));

            var live = new Keyboard(live: true, converter: new PunctuationEchoConverter()) { Punctuation = style };
            live.Type("watasiha,ringo,3ko.");
            Assert.Equal(expected, live.Showing, name + ": ライブ変換");
            live.Type("\n");
            Assert.Equal(expected, live.Host.Output.Single(), name + ": ライブ変換のまま確定");
        }
    }
    [Fact]
    public static void Punctuation_SettingKeepsHalfWidthDotsAndCommas()
    {
        // 設定の句読点を当てるのは 、。 だけ。ドメイン・数字の半角の . , は変えない
        foreach (var style in Enum.GetValues<Meltype.Config.PunctuationStyle>())
        {
            foreach (var (keys, expected) in new[] { ("example.com\n", "example.com"), ("1.5to1,000\n", "1.5と1,000") })
            {
                var k = new Keyboard { Punctuation = style };
                k.Type(keys);
                Assert.Equal(expected, k.Host.Document, style.ToString());
            }
        }
    }
    [Fact]
    public static void Punctuation_SettingReachesShortAndPunctuationOnlyInput()
    {
        const Meltype.Config.PunctuationStyle Period = Meltype.Config.PunctuationStyle.FullWidthCommaPeriod;
        foreach (var (keys, expected) in new[] { ("ha, ", "は，"), (", ", "，"), (". ", "．") })
        {
            var k = new Keyboard(converter: new PunctuationEchoConverter()) { Punctuation = Period };
            k.Type(keys);
            Assert.Equal(expected, k.Showing, keys + "Space で変換");
            k.Type("\n");
            Assert.Equal(expected, k.Host.Output.Single(), keys);
        }

        var after = new Keyboard(converter: new PunctuationEchoConverter()) { Punctuation = Period };
        after.Type("watasiha \n,\n");
        Assert.Equal("私は，", after.Host.Document, "確定したあとに句読点だけを打つ");

        var typing = new Keyboard(converter: new PunctuationEchoConverter()) { Punctuation = Period };
        typing.Type("watasiha,");
        Assert.Equal("わたしは，", typing.Showing, "ライブ変換 OFF で変換する前");
    }
    /// <summary>数字と続くかなをまとめて渡されたときだけ「3個」にする変換エンジン。</summary>
    private sealed class CounterConverter : TestConverter
    {
        public List<string> Received { get; } = [];

        public override string? Convert(string hiragana, string? before) => Map(hiragana);

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before)
        {
            Received.Add(hiragana);
            return Map(hiragana) is { } text ? [new(hiragana, text)] : null;
        }

        private static string? Map(string hiragana) => hiragana switch
        {
            "りんご" => "林檎",
            "こ" => "子",
            "3こ" => "3個",
            "りんご、3こ" => "林檎、3個",
            "3こ、りんご" => "3個、林檎",
            "りんご、3こ。" => "林檎、3個。",
            _ => null,
        };
    }
    [Fact]
    public static void Punctuation_SettingDoesNotSplitDigits()
    {
        // #1712: 句読点の隣の数字も、かなと続けて変換エンジンに渡す (ringo,3ko の こ だけを渡すと「3個」にならない)
        (string? Showing, string Output, List<string> Received) Type(string keys, Meltype.Config.PunctuationStyle style)
        {
            var converter = new CounterConverter();
            var k = new Keyboard(live: true, converter: converter) { Punctuation = style };
            k.Type(keys);
            var showing = k.Showing;
            k.Type("\n");
            return (showing, k.Host.Output.Single(), converter.Received);
        }

        const Meltype.Config.PunctuationStyle Period = Meltype.Config.PunctuationStyle.FullWidthCommaPeriod;
        const Meltype.Config.PunctuationStyle Japanese = Meltype.Config.PunctuationStyle.Japanese;
        var full = Type("ringo,3ko", Period);
        Assert.Equal("林檎，3個", full.Showing);
        Assert.Equal("林檎，3個", full.Output);
        Assert.True(!full.Received.Contains("こ"), "3 と こ を分けて渡さない: " + string.Join(" / ", full.Received));
        Assert.Equal("林檎、3個", Type("ringo,3ko", Japanese).Output);
        Assert.Equal("3個，林檎", Type("3ko,ringo", Period).Output, "数字が句読点の前");
        Assert.Equal("3個、林檎", Type("3ko,ringo", Japanese).Output);
        Assert.Equal("林檎，3個．", Type("ringo,3ko.", Period).Output);
    }
    [Fact]
    public static void Punctuation_CandidatesAreDistinctAsShown()
    {
        // 変換エンジンは 、 の候補に ， も返す。「，．」の設定ではどちらも ， になるので、一覧には 1 つだけ出す
        IReadOnlyList<string> More(string reading) => reading == "、" ? ["、", "，", ",", "・"] : [];
        var k = new Keyboard(converter: new PunctuationEchoConverter(), moreCandidates: More) { Punctuation = Meltype.Config.PunctuationStyle.FullWidthCommaPeriod };
        k.Type(", ");
        k.Press(VirtualKeys.Space);
        var shown = k.Host.View!.Candidates;
        Assert.Equal(1, shown.Count(c => c == "，"), string.Join(" ", shown));
        Assert.True(shown.Contains(",") && shown.Contains("・"), "ほかの候補は残す: " + string.Join(" ", shown));

        var japanese = new Keyboard(converter: new PunctuationEchoConverter(), moreCandidates: More);
        japanese.Type(", ");
        japanese.Press(VirtualKeys.Space);
        Assert.True(japanese.Host.View!.Candidates.Contains("、") && japanese.Host.View.Candidates.Contains("，"), "「、。」の設定では 、 と ， の両方を出す");
    }
    [Fact]
    public static void Punctuation_ChoiceStaysOnPunctuationOnlyInput()
    {
        // 句読点だけを変換して選んだ候補 (、 → ・) は、句読点だけを変換したときにだけ出す。「わたしは、」の 、 は、覚えた変換履歴・Mozc の学習があっても 、 のまま
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history, moreCandidates: reading => reading == "、" ? ["、", "・"] : []);
        k.Type(", ");
        for (var i = 0; i < 10 && k.Host.View!.Candidates[k.Host.View.SelectedIndex] != "・"; i++) k.Press(VirtualKeys.Space);
        k.Press(VirtualKeys.Return);
        Assert.Equal("・", k.Host.Document);

        var again = new Keyboard(history: history);
        again.Type(", ");
        Assert.Equal("・", again.Showing, "句読点だけを変換すると覚えた候補");

        foreach (var (style, expected) in new[] { (Meltype.Config.PunctuationStyle.Japanese, "私は、"), (Meltype.Config.PunctuationStyle.FullWidthCommaPeriod, "私は，"),
            (Meltype.Config.PunctuationStyle.FullWidthCommaKuten, "私は，"), (Meltype.Config.PunctuationStyle.ToutenFullWidthPeriod, "私は、") })
        {
            var live = new Keyboard(live: true, history: history, converter: new SymbolChangingConverter(split: true)) { Punctuation = style };
            live.Type("watasiha,");
            Assert.Equal(expected, live.Showing, style + ": かなと一緒に打った句読点は覚えた候補にしない");
        }
    }
    [Fact]
    public static void Punctuation_TextReadFromAppUsesKutouten()
    {
        // 入力欄から読んだキャレットの前の文字は、設定の句読点 (，) を 、 に戻して文脈にする
        var k = new Keyboard { Punctuation = Meltype.Config.PunctuationStyle.FullWidthCommaPeriod };
        k.Host.PrecedingText = "はい，";
        k.Type("kyou ");
        Assert.Equal("はい、", k.Converter.LastContext, "文脈");
    }
    [Fact]
    public static void Punctuation_ReconversionReadingUsesKutouten()
    {
        // 再変換する文字の読みに入った設定の句読点 (，) は、、 にして変換エンジンに渡す
        var converter = new PunctuationEchoConverter();
        var k = new Keyboard(converter: converter) { Punctuation = Meltype.Config.PunctuationStyle.FullWidthCommaPeriod };
        k.Host.Selection = new ReconversionSelection("わたしは，", "わたしは，");
        k.Press(VirtualKeys.Convert);
        Assert.Equal("私は，", k.Showing);
        Assert.True(converter.Received.All(r => !r.Contains('，')), "変換エンジンには 、 で渡す: " + string.Join(" / ", converter.Received));
    }
    [Fact]
    public static void Punctuation_AfterEnglish()
    {
        // #416: 英字のすぐ後ろの , . も句読点にする
        string Type(string keys, string? before = null, Meltype.Config.PunctuationStyle style = default)
        {
            var k = new Keyboard { Punctuation = style };
            k.Host.PrecedingText = before;
            k.Type(keys);
            return k.Host.Document;
        }
        Assert.Equal("IME。", Type("IME.\n"), "略語の後ろも句点");
        Assert.Equal("Google。", Type("Google.\n"), "句点");
        Assert.Equal("Google、", Type("Google,\n"), "読点");
        Assert.Equal("Google．", Type("Google.\n", style: Meltype.Config.PunctuationStyle.FullWidthCommaPeriod), "設定「句読点」の形");
        Assert.Equal("world.", Type("world.\n", before: "Hello "), "キャレットの前が英語 (Hello ) なら英文の続き");
        Assert.Equal("tetr.io", Type("tetr.io\n"), "英単語の中の . は半角");
        // #1424: 英単語を確定したすぐ後
        Assert.Equal("、", Type(",\n", before: "IME"), "確定した英単語のすぐ後");
        Assert.Equal("IME、", Type("IME\n,\n"), "入力欄の文字が読めないとき");
        Assert.Equal("。", Type(".\n", before: "IME"), "確定した英単語のすぐ後の句点");
        Assert.Equal(",", Type(",\n", before: "GitHub "), "空白の後は英文の続き");
        Assert.Equal("google.com", Type("google.com\n", before: "IME"), "次が英数字の . は半角");
    }
    [Fact]
    public static void Punctuation_IsSavedAsName()
    {
        // 設定ファイルにはほかの選択肢と同じく名前で保存する
        var settings = new Meltype.Config.Settings { Punctuation = Meltype.Config.PunctuationStyle.FullWidthCommaKuten };
        Assert.True(settings.ToJson().Contains("\"Punctuation\": \"FullWidthCommaKuten\""), "名前で保存");
        using var directory = new TempDirectory();
        var path = directory.File("config.json");
        settings.Save(path);
        Assert.Equal(Meltype.Config.PunctuationStyle.FullWidthCommaKuten, Meltype.Config.Settings.Load(path).Punctuation);
        Assert.Equal(Meltype.Config.PunctuationStyle.Japanese, new Meltype.Config.Settings().Punctuation, "既定は 、。");
    }
    [Fact]
    public static void ProperNouns_AreEnglishEvenIfRomajiReadable()
    {
        var cases = new Dictionary<string, string>
        {
            ["amazon"] = "amazon", ["adobe"] = "adobe", ["netflix"] = "netflix", ["spotify"] = "spotify",
            ["kyouhaamazondekaimono"] = "きょうはamazonでかいもの",
            ["nihongonobenkyou"] = "にほんごのべんきょう", // 短い名前 (Ben) は文の途中で英語にしない
            ["suzuki"] = "すずき", // 日本語で書くことが多い名前は固有名詞辞書に入れていない
        };
        foreach (var (typed, expected) in cases)
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, $"「{typed}」");
        }
    }
    [Fact]
    public static void ProperNouns_OfferCanonicalCasing()
    {
        var k = new Keyboard();
        k.Type("googlede");
        k.Press(VirtualKeys.Left); // 最後の文節 (で)
        k.Press(VirtualKeys.Left); // google
        k.Type(" ");
        Assert.Equal("Google", k.Host.View!.Clauses![0], "候補に正しい大文字小文字の形がある");
    }
    [Fact]
    public static void ProperNouns_StayLowercaseInQuotesInAnyField()
    {
        // コードの入力欄でなくても (チャット・Markdown)、引用符・コードの中の名前は直さない
        foreach (var (preceding, typed, expected) in new[]
                 {
                     ("docker pull \"", "mysql", "mysql"),
                     ("require('", "mysql", "mysql"),
                     ("`", "mysql", "mysql"),                                    // Markdown のインラインコード
                     ("```\nconst a = 1;\n", "mysql", "mysql"),                  // Markdown のコードブロック
                     ("これは ", "mysql", "MySQL"),                               // 文章の中は直す
                     ("\"a\" ", "mysql", "MySQL"),                               // 閉じた引用符の後
                     ("don't ", "mysql", "MySQL"),                               // 語の中の '
                     ("\"\n", "mysql", "MySQL"),                                 // 前の行の引用符
                     ("\"a\\\"", "mysql", "mysql"),                              // \" は閉じない
                     ("config = \"\"\"\nhost: ", "mysql", "mysql"),              // 前の行から続く複数行の文字列 (Python)
                     ("x = \"\"\"\nfoo\n\"\"\"\n", "mysql", "MySQL"),            // 閉じた複数行の文字列の次の行
                     ("# \"\"\" in comment\nconfig = \"\"\"\nhost: ", "mysql", "mysql"), // コメントの中の """ は数えない
                     ("marker = '\"\"\"'\nconfig = \"\"\"\nhost: ", "mysql", "mysql"), // 文字列の中の """ は数えない
                     ("```js\n", "mysql", "mysql"),                              // 言語名のあるコードブロック
                     ("```\ncode\n```\n", "mysql", "MySQL"),                     // 閉じたコードブロックの後
                     ("s = \"```\"\n", "mysql", "MySQL"),                        // 文字列の中の ``` は数えない
                 })
        {
            var k = new Keyboard();
            k.Host.PrecedingText = preceding;
            k.Type(typed);
            Assert.Equal(expected, k.Showing, preceding);
        }
    }

    [Fact]
    public static void ProperNouns_AutoCapitalizeMixedInternalUpper()
    {
        var cases = new Dictionary<string, string>
        {
            ["iphone"] = "iPhone",
            ["github"] = "GitHub",
            ["macos"] = "macOS",
            ["iphonede"] = "iPhoneで",
            ["kyouhagithubnipush"] = "きょうはGitHubにpush",
            ["javascript"] = "JavaScript",
            ["typescript"] = "TypeScript",
            ["uikit"] = "UIKit",
            ["uikittoswiftui"] = "UIKitとSwiftUI",
            ["uikitsune"] = "ういきつね",
            ["github."] = "GitHub。",
            ["github..."] = "GitHub...",
            ["...github"] = "...GitHub",
            ["iphone's"] = "iPhone's",
            ["github.example.com"] = "github.example.com",
            ["google.github"] = "google.github",
            ["github@example.com"] = "github@example.com",
            ["example.com/github"] = "example.com/github",
            ["newyork"] = "newyork",
            ["cocacola"] = "cocacola",
            ["mcdonalds"] = "mcdonalds",
            ["google"] = "google",   // 先頭だけ大文字の固有名詞は自動で変えない
            ["python"] = "python",   // コマンド・言語名 (先頭だけ大文字) もそのまま
            ["line"] = "line",       // 全大文字の略語も自動で変えない
            ["IPHONE"] = "IPHONE",   // ユーザーが自分で大文字を打ったときはそのまま
            ["Iphone"] = "Iphone",
        };
        foreach (var (typed, expected) in cases)
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, $"「{typed}」");
        }

        // 変換候補では iPhone が先頭、Space で小文字の iphone にも戻せる
        var conv = new Keyboard();
        conv.Type("iphonede");
        conv.Press(VirtualKeys.Left); // で
        conv.Press(VirtualKeys.Left); // iPhone
        Assert.Equal("iPhone", conv.Host.View!.Clauses![0], "自動大文字化の対象は第1候補になる");
        conv.Type(" ");
        Assert.Equal("iphone", conv.Host.View!.Clauses![0], "Space で小文字のままにも戻せる");

        // ドメインの一部 (github.com・google.github) は、変換しても小文字が第1候補のまま
        var domain = new Keyboard { SeparateKeyRoles = true };
        domain.Type("github.com ");
        Assert.Equal("github", domain.Host.View!.Clauses![0], "ドメインの先頭は小文字が第1候補");
        domain.Type("\ngithub");
        Assert.Equal("GitHub", domain.Showing, "ドメインのまま確定しても小文字として学習しない");
        var sub = new Keyboard { SeparateKeyRoles = true };
        sub.Type("google.github ");
        Assert.Equal("github", sub.Host.View!.Clauses![2], "ドメインの後ろも小文字が第1候補");

        // ユーザー辞書に登録した読み (HasRegisteredReading) でも、登録語の次の英語候補は iPhone → iphone の順
        var userDict = new UserDictionary(null);
        userDict.Add("iphone", "アイフォーン");
        var reg = new Keyboard(userDictionary: userDict);
        reg.Type("iphone ");
        Assert.Equal("アイフォーン|iPhone|iphone", string.Join("|", reg.Host.View!.Candidates.Take(3)), "登録した読みの英語候補も正式表記が先");

        // 予測変換 (Tab + Enter) と自動判定 OFF の英字提案でも同じ表記になる
        foreach (var (typed, expected) in new[] { ("githu", "GitHub"), ("iphon", "iPhone"), ("javascrip", "JavaScript"), ("typescrip", "TypeScript"), ("uiki", "UIKit") })
        {
            var pred = new Keyboard(predictor: new Predictor(null, null, null));
            pred.Type(typed);
            pred.Press(VirtualKeys.Tab);
            pred.Type("\n");
            Assert.Equal(expected, pred.Host.Document, $"予測: {typed}");
        }
        var manual = new Keyboard { Manual = true };
        manual.Type("github");
        Assert.True(manual.Host.View?.Hint?.StartsWith("Tab → GitHub (英字に)", StringComparison.Ordinal) == true, manual.Host.View?.Hint ?? "");

        // F9 (全角英数) や F10 2 回 (すべて大文字) で確定しても、小文字としては学習しない
        var f9 = new Keyboard();
        f9.Type("github");
        f9.Press(VirtualKeys.F9);
        f9.Type("\n");
        Assert.Equal("ｇｉｔｈｕｂ", f9.Host.Document);
        f9.Type("github");
        Assert.Equal("GitHub", f9.Showing, "F9 で全角にした後は小文字として学習しない");

        var f10Upper = new Keyboard();
        f10Upper.Type("github");
        f10Upper.Press(VirtualKeys.F10);
        f10Upper.Press(VirtualKeys.F10);
        f10Upper.Type("\n");
        Assert.Equal("GITHUB", f10Upper.Host.Document);
        f10Upper.Type("github");
        Assert.Equal("GitHub", f10Upper.Showing, "F10 で大文字にした後は小文字として学習しない");

        // F10 で小文字にして確定した語は、次から所有格・再変換も含め小文字のままにする
        var f10 = new Keyboard();
        f10.Type("github");
        f10.Press(VirtualKeys.F10);
        f10.Type("\n");
        Assert.Equal("github", f10.Host.Document);
        f10.Type("github");
        Assert.Equal("github", f10.Showing, "F10 で小文字を選んだ後は小文字のまま");
        f10.Type("'s");
        Assert.Equal("github's", f10.Showing, "小文字を覚えた語は所有格も小文字のまま");
        f10.Type("\n");
        f10.Host.Selection = new ReconversionSelection("github wo miru", "github wo miru");
        f10.Press(VirtualKeys.Convert);
        Assert.Equal("github をみる", f10.Showing, "小文字を覚えた語は再変換でも小文字のまま");

        // 変換候補で小文字を選んだ語も、次から小文字のままにし、正式表記を選び直したときだけ戻す
        var choice = new Keyboard();
        choice.Type("iphonede");
        choice.Press(VirtualKeys.Left); // で
        choice.Press(VirtualKeys.Left); // iPhone
        choice.Type(" ");               // iphone
        choice.Type("\n");
        Assert.Equal("iphoneで", choice.Host.Document);
        choice.Type("iphonede");
        Assert.Equal("iphoneで", choice.Showing, "候補で小文字を選んだ後は小文字のまま");
        choice.Press(VirtualKeys.Left); // で
        choice.Press(VirtualKeys.Left); // iphone
        choice.Type("   ");             // iPhone → Iphone → IPHONE
        Assert.Equal("IPHONE", choice.Host.View!.Clauses![0]);
        choice.Type("\n");
        choice.Type("iphonede");
        Assert.Equal("iphoneで", choice.Showing, "全大文字を選んでも小文字の学習は消さない");
        choice.Press(VirtualKeys.Left); // で
        choice.Press(VirtualKeys.Left); // iphone
        choice.Type(" ");               // iPhone
        choice.Type("\n");
        choice.Type("iphone");
        Assert.Equal("iPhone", choice.Showing, "候補で正式表記を選び直したら戻る");

        // ユーザーの propernouns.txt は同梱の表記を上書きでき、追加した語も自動で直す
        using var userDir = new TempDirectory();
        userDir.Write("propernouns.txt", "github MyApp");
        var nouns = ProperNouns.Load(userDir.Path);
        Assert.Equal(null, nouns.AutoCanonical("github"), "ユーザーの propernouns.txt で小文字に上書きできる");
        Assert.Equal("MyApp", nouns.AutoCanonical("myapp"), "ユーザーの propernouns.txt で追加した語も自動で直す");
    }
    [Fact]
    public static void Symbols_StartComposition()
    {
        // 報告: かぎかっこが入力できない。
        var cases = new Dictionary<string, string>
        {
            ["[kagi]"] = "「かぎ」", ["-"] = "ー", ["/"] = "/", ["z/"] = "・", ["#"] = "#", ["("] = "(", [")"] = ")", ["]"] = "」", ["@"] = "@", [",,,"] = ",,,", ["\\"] = "￥", [","] = "、",
            // 報告: Shift で打つ記号が全角で打てない、/ が打てない。英語の中では半角のまま。
            ["$%&"] = "＄％＆", ["kyouha(tenki)"] = "きょうは(てんき)", ["hello@example"] = "hello@example",
            ["tetr.io"] = "tetr.io", ["Wakatte.TV"] = "Wakatte.TV", ["J-core"] = "J-core", ["p-hub"] = "p-hub", ["talk-admin"] = "talk-admin",
            // 報告 (#1349): かなの後ろの子音だけの語の後の - が長音になる (きょうはptーquery-digest)。ん (n-to・nn-to) の後は長音
            ["pt-query-digest"] = "pt-query-digest",
            ["kyouhapt-query-digest"] = "きょうはpt-query-digest",
            ["kyouhals-files"] = "きょうはls-files",
            ["n-to"] = "んーと",
            ["nn-to"] = "んーと",
            // 報告: ca / cu / co で か く こ
            ["cacuco"] = "かくこ", ["iijane"] = "いいじゃね", ["shoucanshi"] = "しょうかんし", ["vanpaia"] = "ゔぁんぱいあ", ["wyiwye"] = "ゐゑ", ["GPL3.0"] = "GPL3.0", ["3.14desu"] = "3.14です", ["oknotasuku"] = "okのたすく",
            // Markdown 記法の ` を半角にする (#1301)。
            ["`"] = "`", ["```"] = "```", ["kyouha`made"] = "きょうは`まで",
        };
        foreach (var (typed, expected) in cases)
        {
            // 先頭の / $ @ の語 (#193) は SigilWord_* で確かめる。ここは変換ボックスに入れたときの記号。
            var k = new Keyboard { SigilWords = false };
            k.Type(typed);
            Assert.Equal(expected, k.Showing, $"「{typed}」");
        }
        var ramen = new Keyboard();
        ramen.Type("ra-men\n");
        Assert.Equal("らーめん", ramen.Host.Document, "日本語の長音の打ち方は変えない");
    }
    [Fact]
    public static void MarkdownMarker_SpaceCommitsHalfWidth()
    {
        // #1301: 見出し・リスト・引用の記号を、変換区間の先頭で Space を押すと半角のまま確定する。
        foreach (var (typed, committed) in new Dictionary<string, string>
        {
            ["-"] = "- ",
            [">"] = "> ",
            ["*"] = "* ",
            ["+"] = "+ ",
            ["#"] = "# ",
            ["##"] = "## ",
            ["######"] = "###### ",
        })
        {
            var k = new Keyboard();
            k.Type(typed + " ");
            Assert.Equal(committed, k.Host.Document, $"「{typed}」+ Space");
        }
    }
    // #2224
    [Fact]
    public static void StarAndPlusBeforeEnglishAreHalfWidth()
    {
        foreach (var (typed, committed) in new Dictionary<string, string>
        {
            ["*excel\n"] = "*excel",
            ["+excel\n"] = "+excel",
            ["*excel "] = "*excel ",
            // 日本語の前後・数字の前・式の中は全角のまま
            ["*chuui\n"] = "＊ちゅうい",
            ["+chuui\n"] = "＋ちゅうい",
            ["kyou+\n"] = "きょう＋",
            ["+81\n"] = "＋81",
            ["1+2\n"] = "1＋2",
        })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(committed, k.Host.Document, $"「{typed}」");
        }
        // 長音を足すときと見分けられない - だけの入力は変えない (サーバ の後にカーソルを置いて -)
        var server = new Keyboard();
        server.Host.PrecedingText = "サーバ";
        server.Type("-\n");
        Assert.Equal("ー", server.Host.Output.Single());
    }
    [Fact]
    public static void ExclamationBeforeEnglishAtWordStartIsHalfWidth()
    {
        // Claude Code・Jupyter の !git (シェルのコマンドの実行) は、全角の ！ だとコマンドにならない
        foreach (var (typed, committed) in new Dictionary<string, string>
        {
            ["!git status\n"] = "!git status",
            ["!ls\n"] = "!ls",
            ["!!git\n"] = "!!git",
            ["!pip install\n"] = "!pip install",
            // 後ろが日本語・文末・語の途中は全角のまま
            ["!chuui\n"] = "！ちゅうい",
            ["sugoi!\n"] = "すごい！",
            ["yatta! google\n"] = "やった！google",
            ["nanto!google\n"] = "なんと！google",
        })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(committed, k.Host.Document, $"「{typed}」");
        }
    }
    [Fact]
    public static void MarkdownMarker_FullWidthCandidatesViaTabAndShiftSpace()
    {
        // Space は半角の記号 + 空白で確定するので、全角の候補は Tab か Shift+Space で出す。
        foreach (var (marker, full) in new[] { ("#", "＃"), ("+", "＋") })
        {
            var k = new Keyboard(tabConversion: true);
            k.Type(marker);
            k.Press(VirtualKeys.Tab);
            Assert.True(k.Host.View?.Converting == true, $"Tab: 「{marker}」で変換が始まる");
            Assert.True(k.Host.View!.Candidates.Contains(full),
                $"Tab: 「{marker}」の候補に {full} がある: " + string.Join(",", k.Host.View.Candidates));

            k = new Keyboard();
            k.Type(marker);
            k.TypeKeys((VirtualKeys.Space, true));
            Assert.True(k.Host.View?.Converting == true, $"Shift+Space: 「{marker}」で変換が始まる");
            Assert.True(k.Host.View!.Candidates.Contains(full),
                $"Shift+Space: 「{marker}」の候補に {full} がある: " + string.Join(",", k.Host.View.Candidates));
        }
    }
    [Fact]
    public static void MarkdownMarker_StarsSurviveSpaceCommit()
    {
        // Space で確定しても、表示と同じ半角のまま (Display を通らない確定の経路)
        foreach (var typed in new[] { "*italic* ", "**bold** " })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(typed, k.Host.Document, $"「{typed}」");
        }
    }
    [Fact]
    public static void MarkdownMarker_SpaceConversionStartsWithHalfWidth()
    {
        // Space で変換したときも、最初の候補は入力中の表示と同じ半角
        foreach (var (typed, expected) in new Dictionary<string, string>
        {
            ["**kyou** "] = "**今日**",
            ["*kyou* "] = "*今日*",
            ["--- "] = "---",
            // 条件に当たらないものは、最初の候補が今までどおり
            ["*chuui "] = "＊ちゅうい",
            ["-- "] = "ーー",
        })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, string.Concat(k.Host.View!.Clauses!), $"「{typed}」の文節の最初の候補");
        }

        // 全角の候補も残る
        var star = new Keyboard();
        star.Type("**kyou** ");
        star.Press(VirtualKeys.Left);
        Assert.True(star.Host.View!.Candidates.Contains("＊＊"), "全角の候補が残る: " + string.Join(",", star.Host.View.Candidates));

        // Space で変換して Enter で確定しても、確定結果が半角のまま
        foreach (var (typed, expected) in new[]
        {
            ("**kyou** ", "**今日**"),
            ("*kyou* ", "*今日*"),
            ("--- ", "---"),
        })
        {
            var k = new Keyboard();
            k.Type(typed);
            k.Press(VirtualKeys.Return); // Space の後に Enter
            Assert.Equal(expected, k.Host.Document, $"「{typed}」+ Space → Enter");
        }
    }
    [Fact]
    public static void NotMarkdownMarker_WhenKanaBefore()
    {
        // かなのあとのマーカーは、Space で記号として確定せず、変換を始める。
        foreach (var marker in new[] { ">", "#" })
        {
            var k = new Keyboard();
            k.Type("kyou" + marker + " ");
            Assert.True(k.Host.View?.Converting == true, $"「kyou{marker}」+ Space");
            Assert.Equal("", k.Host.Document, $"「kyou{marker}」+ Space");
        }
    }
    [Fact]
    public static void NotMarkdownMarker_TooManyHashes()
    {
        // 見出しは 6 段まで。7 つは確定せず (変換に回る)。
        var k = new Keyboard();
        k.Type("#######");
        k.Type(" ");
        Assert.True(k.Host.View?.Converting == true, "Space で変換を始める");
        Assert.Equal("", k.Host.Document, "見出しとして確定しない");
    }
    [Fact]
    public static void Numbers_StayHalfWidth()
    {
        var k = new Keyboard();
        k.Type("2025");
        Assert.Equal("2025", k.Showing, "数字だけなら半角のまま");
        k.Type(" ");
        // 報告: 1 だけで変換しても ① などが出ない。日本語の中・文の頭では Space で変換して候補を出す (1 番目は半角の数字のまま)。
        Assert.True(k.Host.View is { Converting: true } view && view.Clauses![0] == "2025", "数字だけでも Space で変換する");
        k = new Keyboard();
        k.Host.PrecedingText = "I have ";
        k.Type("2 ");
        Assert.Equal("2 ", k.Host.Output.Single(), "英文の中の数字は Space で確定して空白");

        k = new Keyboard();
        k.Type("3ji");
        Assert.Equal("3じ", k.Showing, "数字の後にかなが続けば日本語");
        Assert.Equal("2025年10月", TextChars.NormalizeHalfWidth("２０２５年１０月", "2025ねん10がつ"), "変換エンジンが全角にした数字は半角に戻す");
        Assert.Equal("１つ", TextChars.NormalizeHalfWidth("１つ", "ひとつ"), "読みに半角数字が無ければそのまま");
    }
    [Fact]
    public static void SpaceAroundEnglish_AddsHalfWidthSpaces()
    {
        // Twitter の要望: 半角英語の前後に半角スペース (設定、最初は OFF)
        foreach (var (text, before, after, expected) in new (string, string?, string?, string)[]
        {
            ("今日はGitHubにpushした", null, null, "今日は GitHub に push した"),
            ("iPhone15を買った", null, null, "iPhone15 を買った"),
            ("3時に行く", null, null, "3時に行く"),                  // 数字だけには入れない
            ("GitHubで、pushした。", null, null, "GitHub で、push した。"), // 記号の隣には入れない
            ("C++の本", null, null, "C++ の本"),
            ("Hello.今日は", null, null, "Hello.今日は"),            // 語の端の記号の後ろには入れない
            ("に", "GitHub", null, " に"),                           // 前に確定した英単語に続ける
            ("GitHub", "今日は", "に", " GitHub "),                  // キャレットの前後が日本語
            ("I want to go", null, null, "I want to go"),          // 英文はそのまま
            // #2930: 々 〆 〇 も漢字と同じく日本語の文字
            ("日々GitHubを使う", null, null, "日々 GitHub を使う"),
            ("色々APIを試す", null, null, "色々 API を試す"),
            ("締〆API", null, null, "締〆 API"),
            ("〇GitHub", null, null, "〇 GitHub"),
            ("GitHub", "日々", null, " GitHub"),
            // 々 〆 〇 と英単語の間が空白・記号なら入れない
            ("日々 GitHubを使う", null, null, "日々 GitHub を使う"),
            ("日々　GitHubを使う", null, null, "日々　GitHub を使う"),
            ("日々\"GitHub\"を使う", null, null, "日々\"GitHub\"を使う"),
            ("日々,APIを試す", null, null, "日々,API を試す"),
            ("締〆、API", null, null, "締〆、API"),
            ("〇 GitHub", null, null, "〇 GitHub"),
            ("GitHub", "日々 ", null, "GitHub"),
            ("GitHub", "日々　", null, "GitHub"),
            ("GitHub", "日々\"", null, "GitHub"),
            ("GitHub", "日々,", null, "GitHub"),
            ("GitHub", null, " 日々", "GitHub"),
            ("GitHub", null, "　日々", "GitHub"),
            ("GitHub", null, "\"日々", "GitHub"),
            ("GitHub", null, ",日々", "GitHub"),
            ("日々", "GitHub ", null, "日々"),
            ("日々", "GitHub\"", null, "日々"),
            // 英単語の入っていない日本語の文: 文末には入れず、キャレットの前の英単語との間には入れる
            ("今日はGitHubにpushしてからReviewを頼んで、CIが通ったのでmergeしておきました", null, null, "今日は GitHub に push してから Review を頼んで、CI が通ったので merge しておきました"),
            ("今日はいい天気ですね", "GitHub", null, " 今日はいい天気ですね"),
            ("今日はいい天気ですね", "I pushed to GitHub. ", null, "今日はいい天気ですね"), // 英文の文末の . の後ろには入れない
            ("今日はいい天気ですね", "GitHub", "", " 今日はいい天気ですね"),
            // "" の中にキャレットを置いて打つ: キャレットの前が記号なら入れない
            ("今日は", "\"", null, "今日は"),
            ("GitHub", "\"", null, "GitHub"),
            ("GitHubを使う", "\"", null, "GitHub を使う"),
            ("日々", "GitHub \"", null, "日々"),
        })
        {
            Assert.Equal(expected, EnglishSpacing.Apply(ComposedText.Of(SpanKind.Japanese, text), before, after, english: true, numbers: false).Text, text);
        }
    }
    [Fact]
    public static void SpaceAroundEnglish_AroundKanaCandidatesOfEnglishClauses()
    {
        // 英語の文節のかな・漢字の入った候補は日本語の区間。中の英字の前後と、前の英語の区間との間に空白を入れる
        var settings = new Settings { SpaceAroundEnglish = true };
        string Commit(ComposedText text) => NotationRules.Commit(text, null, null, settings).Text;
        Assert.Equal("今日は midi か", Commit(ComposedText.Kana("今日は") + ClauseText.Candidate(new Clause.English("midika", ["midiか"]), "midiか")));
        Assert.Equal("GitHub ハロー", Commit(ComposedText.English("GitHub") + ClauseText.Candidate(new Clause.English("hello", ["ハロー"]), "ハロー")));
        Assert.Equal("GitHubHello", Commit(ComposedText.English("GitHub") + ClauseText.Candidate(new Clause.English("hello", ["Hello"]), "Hello")));
        // 互換漢字 (U+FA11 の 﨑) も日本語の文字
        Assert.Equal("\uFA11 Lab", Commit(ClauseText.Candidate(new Clause.English("zh", ["\uFA11Lab"]), "\uFA11Lab")));
    }
    [Fact]
    public static void SpaceAroundEnglish_WhenTypingInTheCompositionBox()
    {
        // #248: 英数を使わず、変換ボックスの中で英語と日本語を判定して打っても、設定 Settings.SpaceAroundEnglish が効く
        foreach (var (typed, expected) in new[]
        {
            ("kyouhaGooglenipushshita\n", "きょうは Google に push した"),
            ("pingwoutsu\n", "ping をうつ"),
            ("meetingga\n", "meeting が"),
            ("kyouhashoppingniiku\n", "きょうは shopping にいく"),
            // 別々に確定しても、前に確定した英単語との間に入れる
            ("GitHub\nni\n", "GitHub に"),
            // 日本語で終わる文の文末には入れず、前に確定した英単語との間には入れる
            ("kyouhaGooglenipushshitekaraReviewwotanondenemasita\n", "きょうは Google に push してから Review をたのんでねました"),
            ("GitHub\nkyouhaiitenkidesune\n", "GitHub きょうはいいてんきですね"),
            ("GitHub kyouhaiitenkidesune\n", "GitHub きょうはいいてんきですね"),
            ("GitHub\nkyouha\niitenkidesune\n", "GitHub きょうはいいてんきですね"),
        })
        {
            var k = new Keyboard { SpaceAroundEnglish = true };
            k.Type(typed);
            Assert.Equal(expected, k.Host.Document, typed);
        }
        // "" の中にキャレットを置いて打つ: キャレットの前の " との間には入れない
        foreach (var (typed, expected) in new[]
        {
            ("kyouha\n", "きょうは"),
            ("GitHub\n", "GitHub"),
            ("GitHubwotukau\n", "GitHub をつかう"),
        })
        {
            var k = new Keyboard { SpaceAroundEnglish = true };
            k.Host.PrecedingText = "\"";
            k.Type(typed);
            Assert.Equal(expected, k.Host.Document, typed);
        }
    }
    [Fact]
    public static void SlashAtStart_IsMiddleDotInText()
    {
        // 文章の入力欄の打ち始めの / は ・ (Microsoft IME と同じ)。続けて打てば日本語のまま。
        var k = new Keyboard();
        k.Type("/");
        Assert.Equal("・", k.Showing);
        k.Type("kyou");
        Assert.Equal("・きょう", k.Showing);
        // Space で / にしてから名前を打つと、/ を確定して、名前は半角のままアプリへ渡す。名前の後の空白で日本語に戻る。
        k = new Keyboard();
        k.Type("/ ");
        Assert.Equal("/", k.Showing);
        k.Type("help");
        Assert.Equal("/", string.Concat(k.Host.Output));
        Assert.True(!k.Captured && k.InSigilWord, "/help の help はアプリへ");
        Assert.Equal("/help", k.Host.Document, "help はアプリへ");
        k.Type(" kyou");
        Assert.Equal("きょう", k.Showing);
        // 改行した後の行の先頭の / も ・ (1 回目の Enter は確定だけ)。
        k = new Keyboard();
        k.Type("kyouha\n\n/");
        Assert.Equal("・", k.Showing);
        // コードエディターのコードの中は今までどおり、そのままアプリへ渡す。
        k = new Keyboard { Code = true };
        k.Type("/help");
        Assert.True(!k.Captured && k.InSigilWord, "コードの /help はアプリへ");
    }

    // #443
    [Fact]
    public static void ParenthesesCanBeFullWidth()
    {
        var k = new Keyboard { Symbols = { ["()"] = "（）" } };
        k.Type("kyouha(nihongo)\n");
        Assert.Equal("きょうは（にほんご）", k.Host.Document, "日本語の中");
        var after = new Keyboard { Symbols = { ["()"] = "（）" } };
        after.Type("Google(kensaku)\n");
        Assert.Equal("Google（けんさく）", after.Host.Document, "英字の直後でも全角");
        var normal = new Keyboard();
        normal.Type("kyouha(nihongo)\n");
        Assert.Equal("きょうは(にほんご)", normal.Host.Document, "OFF は今までどおり");
    }

    // #502
    [Fact]
    public static void SymbolStyleCanBeChosen()
    {
        var k = new Keyboard { Symbols = { ["[]"] = "［］", ["/"] = "／" } };
        k.Type("[nihongo]aiueo/kakikukeko\n");
        Assert.Equal("［にほんご］あいうえお／かきくけこ", k.Host.Document);
        var normal = new Keyboard();
        normal.Type("[nihongo]\n");
        Assert.Equal("「にほんご」", normal.Host.Document, "OFF は今までどおり");
    }

    // #495
    [Fact]
    public static void MoreThanThreeSlashesExtendTheEllipsis()
    {
        var expected = new[] { (3, "…"), (4, "……"), (6, "……"), (7, "………") };
        foreach (var (count, ellipsis) in expected)
        {
            var k = new Keyboard();
            k.Type("naruhodo" + new string('/', count) + "\n");
            Assert.Equal("なるほど" + ellipsis, k.Host.Document, $"/ を {count} 個");
        }
    }

    [Fact]
    public static void SpaceAroundNumbers()
    {
        // #958: 設定 Settings.SpaceAroundNumbers。英単語の設定とは別に切り替える
        foreach (var (text, before, after, english, expected) in new (string, string?, string?, bool, string)[]
        {
            ("この処理を3回実行します", null, null, false, "この処理を 3 回実行します"),
            ("ファイルを5個選択します", null, null, false, "ファイルを 5 個選択します"),
            ("3,000円です", null, null, false, "3,000 円です"),
            ("３回", null, null, false, "３回"),                         // 全角数字には入れない
            ("GitHubに3回push", null, null, false, "GitHubに 3 回push"), // 英単語の設定が OFF なら英単語には入れない
            ("GitHubに3回push", null, null, true, "GitHub に 3 回 push"),
            ("回", "3", null, false, " 回"),                             // 前に確定した数字に続ける
            ("3", "今日は", "回", false, " 3 "),
            ("を", "iPhone15", null, false, "を"),                     // 前の語に英字があれば英単語の設定に従う (5 だけを見ない: #1072 のレビュー)
            ("を", "iPhone15", null, true, " を"),
            ("買う", null, "15Pro", false, "買う"),                     // キャレットの後ろの語も同じ
        })
        {
            Assert.Equal(expected, EnglishSpacing.Apply(ComposedText.Of(SpanKind.Japanese, text), before, after, english, numbers: true).Text, text);
        }
    }
}
