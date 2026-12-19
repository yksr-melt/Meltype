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

/// <summary>予測変換。</summary>
public static class PredictionTests
{
    [Fact]
    public static void Prediction_RelearnsTheReadingThatRankedFirst()
    {
        var conversions = new ConversionHistory(null);
        conversions.Remember("じ", "時");
        Assert.True(conversions.Get("とき") is null, "同じ漢字でも別の読みには覚えない");

        var phrases = new PhraseHistory(null);
        phrases.Remember("いちじつ", "一日");
        phrases.Remember("いちにち", "一日");
        phrases.Remember("いちにち", "一日");
        Assert.Equal("いちにち", phrases.ReadingOf("一日", "いち"), "登録順でなく予測の先頭の読みで覚え直す");
        Assert.Equal("いちじつ", phrases.ReadingOf("一日", "いちじ"), "打ったかなに合う読みだけを使う");
    }

    [Fact]
    public static void Prediction_RemembersCommittedPhrase()
    {
        // #38: 確定した語句を覚え、次に読みを打ちかけたら予測の候補に出す。Tab で選んで Enter で確定
        var k = new Keyboard(predictor: new Predictor(new PhraseHistory(null), null, null));
        k.Type("kyou ");
        k.Press(VirtualKeys.Return);
        Assert.Equal("今日", k.Host.Document);
        k.Type("kyo");
        Assert.True(k.Host.View!.Predictions?.Contains("今日") == true, "予測の候補に出る: " + string.Join(",", k.Host.View.Predictions ?? []));
        k.Press(VirtualKeys.Tab);
        Assert.Equal("今日", k.Showing);
        Assert.Equal(0, k.Host.View!.SelectedPrediction);
        k.Press(VirtualKeys.Return);
        Assert.Equal("今日今日", k.Host.Document);
    }
    [Fact]
    public static void Prediction_PhraseCommittedOnceComesAfterRegisteredWords()
    {
        // #3106: 誤変換のまま 1 回確定した語句が、登録した語より前に出ていた
        var once = new Keyboard(converter: new MisconvertingConverter(), predictor: new Predictor(new PhraseHistory(null), () => [("かいぎしりょう", "会議資料")], null));
        once.Type("kaigisiryou \n");
        Assert.Equal("会議死霊", once.Host.Document);
        once.Type("kaigi");
        Assert.Equal("会議資料,会議死霊", string.Join(",", once.Host.View!.Predictions ?? []));

        // 1 回だけ確定した語句が候補の数 (5 件) だけあっても、登録した語は出る
        (string Reading, string Text)[] committed = [("かいぎしつ", "会議室"), ("かいぎちゅう", "会議中"), ("かいぎのあと", "会議の後"), ("かいぎがながい", "会議が長い"), ("かいぎにでる", "会議に出る")];
        var phrases = new PhraseHistory(null);
        foreach (var (reading, text) in committed) phrases.Remember(reading, text);
        var predictor = new Predictor(phrases, () => [("かいぎしりょう", "会議資料")], null);
        Assert.Equal("会議資料,会議に出る,会議が長い,会議の後,会議中", string.Join(",", predictor.PredictJapanese("かいぎ")));

        // 2 回確定した語句は、登録した語より前に出る
        phrases.Remember("かいぎしつ", "会議室");
        Assert.Equal("会議室,会議資料,会議に出る,会議が長い,会議の後", string.Join(",", predictor.PredictJapanese("かいぎ")));
    }
    private sealed class MisconvertingConverter : TestConverter
    {
        public override string? Convert(string hiragana, string? before) => hiragana == "かいぎしりょう" ? "会議死霊" : null;
    }
    [Fact]
    public static void Prediction_FromLastClause()
    {
        // 読み全体 (たんいをとる) の続きが無くても、最後の文節 (とる) の続きを出す。選ぶと前の文節は見えているとおりに残す
        // 前の文節とつながらない候補 (単位をトルコ料理) は出さない。最後の文節の文字 (取る) か読み (とる) で始まる候補だけ
        var phrases = new PhraseHistory(null);
        phrases.Remember("とるこりょうり", "トルコ料理");
        phrases.Remember("とることができる", "取ることができる");
        var k = new Keyboard(live: true, predictor: new Predictor(phrases, null, null));
        k.Type("tanniwotoru");
        Assert.Equal("単位を取る", k.Showing);
        Assert.Equal("取ることができる", string.Join(",", k.Host.View!.Predictions ?? []));
        k.Press(VirtualKeys.Tab);
        Assert.Equal("単位を取ることができる", k.Showing);
        k.Press(VirtualKeys.Return);
        Assert.Equal("単位を取ることができる", k.Host.Document);

        // ライブ変換が OFF なら、最後の文節では引かない (打鍵ごとに変換を増やさない)
        var off = new Keyboard(predictor: new Predictor(phrases, null, null));
        off.Type("tanniwotoru");
        Assert.True(off.Host.View!.Predictions is null, "OFF: " + string.Join(",", off.Host.View.Predictions ?? []));
    }
    [Fact]
    public static void Prediction_EnglishAtEndUsesWholeReading()
    {
        // 英語として見せている語で終わるとき (きょうはMake) は、前に残す文字が分からないので、最後の文節 (まけ) の続きは出さずに読み全体の続きだけにする
        var phrases = new PhraseHistory(null);
        phrases.Remember("まけおしみ", "負け惜しみ");
        phrases.Remember("きょうはまけた", "今日は負けた");
        var k = new Keyboard(live: true, predictor: new Predictor(phrases, null, null));
        k.Type("kyouhaMake");
        Assert.True(k.Showing!.EndsWith("Make", StringComparison.Ordinal), k.Showing);
        Assert.Equal("今日は負けた", string.Join(",", k.Host.View!.Predictions ?? []));

        // 同じ読みでも、日本語で見えていれば最後の文節の続きを出す
        var japanese = new Keyboard(live: true, predictor: new Predictor(phrases, null, null));
        japanese.Type("kyouhamake");
        Assert.Equal("今日は負け", japanese.Showing);
        Assert.True(japanese.Host.View!.Predictions?.Contains("負け惜しみ") == true, "最後の文節の続き: " + string.Join(",", japanese.Host.View.Predictions ?? []));
    }
    [Fact]
    public static void Prediction_TypingAfterTabCommitsIt()
    {
        // Tab で予測の候補を選んだあと、Enter を押さずに続けて打ったら、その候補で確定して続きを入力する (選ぶ前の打ちかけに戻さない)
        var phrases = new PhraseHistory(null);
        phrases.Remember("きょうのよてい", "今日の予定");
        var k = new Keyboard(predictor: new Predictor(phrases, null, null));
        k.Type("kyou");
        k.Press(VirtualKeys.Tab);
        Assert.Equal("今日の予定", k.Showing);
        k.Type("ha");
        Assert.Equal("今日の予定", k.Host.Document);
        Assert.Equal("は", k.Showing);
    }
    [Fact]
    public static void Prediction_BackSpaceAfterTabDoesNotCommit()
    {
        // Tab で予測の候補を選んだあとの BackSpace は、確定せずに、選ぶ前の打ちかけから 1 文字消す
        var phrases = new PhraseHistory(null);
        phrases.Remember("きょうのよてい", "今日の予定");
        var k = new Keyboard(predictor: new Predictor(phrases, null, null));
        k.Type("kyou");
        k.Press(VirtualKeys.Tab);
        Assert.Equal("今日の予定", k.Showing);
        k.Press(VirtualKeys.Back);
        Assert.Equal("", k.Host.Document);
        Assert.Equal("きょ", k.Showing);
    }
    [Fact]
    public static void Prediction_CompletesEnglishWord()
    {
        // #38: 英単語の打ちかけ (decis) から続きの候補 (decision, decisions …)
        var k = new Keyboard(predictor: new Predictor(null, null, null));
        k.Host.PrecedingText = "I made ";
        k.Type("decis");
        var predictions = k.Host.View!.Predictions ?? [];
        Assert.True(predictions.Contains("decision") && predictions.Contains("decisions"), string.Join(",", predictions));
        var typing = k.Showing;
        k.Press(VirtualKeys.Tab);
        k.Press(VirtualKeys.Tab);
        k.Press(VirtualKeys.Escape);
        Assert.Equal(typing, k.Showing, "Esc で選ぶのをやめる (打った内容は残る)");
        Assert.Equal(-1, k.Host.View!.SelectedPrediction);
        k.Press(VirtualKeys.Tab);
        var first = predictions[0];
        k.Press(VirtualKeys.Return);
        Assert.Equal(first, k.Host.Document);
    }
    [Fact]
    public static void Prediction_OffWithoutPredictor()
    {
        var k = new Keyboard();
        k.Type("decis");
        Assert.True(k.Host.View!.Predictions is null, "予測の元が無ければ出さない");
    }
    [Fact]
    public static void Predictions_DoNotConvertTheRomajiOfAnEnglishTail()
    {
        // 予測の続きは見えている文節の並びの最後の文節から探す。英字で見せている goo を ごお と読んだ読み全体は変換エンジンに頼まない
        var converter = new RequestRecorder();
        var k = new Keyboard(live: true, converter: converter, predictor: new Predictor(new PhraseHistory(null), null, null));
        k.Type("kyouhagoo");
        Assert.Equal("きょうはgoo", k.Showing);
        Assert.True(!converter.Requests.Any(r => r.Contains("ごお", StringComparison.Ordinal)), string.Join(",", converter.Requests));
    }
    private sealed class RequestRecorder : TestConverter
    {
        public List<string> Requests { get; } = [];

        public override string? Convert(string hiragana, string? before)
        {
            lock (Requests) Requests.Add(hiragana);
            return null;
        }
    }
    [Fact]
    public static void Predictions_DoNotRememberTheKanaOfAnEnglishSegment()
    {
        // 変換していない入力の読みは英語の区間もかなに読む (hello → へっぉ) ので、英語の区間がある入力は予測のために覚えない
        var phrases = new PhraseHistory(null);
        var k = new Keyboard(live: true, converter: new KyouhaConverter(), predictor: new Predictor(phrases, null, null));
        k.Type("kyouhahello\n");
        Assert.Equal("今日はhello", k.Host.Document);
        Assert.True(!phrases.StartingWith("きょうは").Any(), string.Join(",", phrases.StartingWith("きょうは")));
        k.Type("kyouha\n");
        Assert.True(phrases.StartingWith("きょう").Contains("今日は"), "日本語だけの入力は覚える");
    }
}
