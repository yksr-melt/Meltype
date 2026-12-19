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

/// <summary>変換の候補の一覧 (足す候補・並べ方・ユーティリティ変換)。</summary>
public static class ClauseCandidatesTests
{
    [Fact]
    public static void RelativeDateAndEraConversions_OfferCalendarValues()
    {
        var now = new DateTime(2026, 11, 10, 23, 45, 0);
        foreach (var (raw, expected) in new[] {
            ("3nitigo", "2026年11月13日(金)"), ("raishuunokinnyoubi", "2026年11月20日(金)"),
            ("kongetumatu", "2026年11月30日(月)"), ("30fungo", "2026-11-11 00:15"),
            ("ototoi", "2026年11月8日(日)"), ("sakiototoi", "2026年11月7日(土)"), ("kinou", "2026年11月9日(月)"),
            ("1nenngo", "2027年11月10日(水)"), ("3nennmae", "2023年11月10日(金)"),
            ("1kagetugo", "2026年12月10日(木)"),
            ("2019nenn", "平成31年"), ("2019nenn", "令和元年"),
            ("reiwagannnenn", "2019年"), ("heisei7nenn", "1995年"), ("1995nenn", "今年31歳（30〜31歳）"),
            ("heisei31nenn", "2019年"), ("meijigannnenn", "1868年"), ("1989nenn", "昭和64年"), ("1989nenn", "平成元年"),
        })
            Assert.Contains(expected, Candidates(raw, now));
        // 元号の範囲を超える年は換算しない
        Assert.DoesNotContain(Candidates("heisei32nenn", now), c => c.StartsWith("今年", StringComparison.Ordinal));
    }

    private static IReadOnlyList<string> Candidates(string raw, DateTime now)
    {
        var k = new Keyboard(now: () => now);
        k.Type(raw + " ");
        return k.Host.View?.Candidates ?? [];
    }

    [Fact]
    public static void UtilityRanking_RemembersTheTimeFormatAndDoesNotReplaceTheFirstCandidate()
    {
        var formats = new ChoiceCounts(null, "ユーティリティ変換の書式の学習データ");
        var ordinary = new ConversionHistory(null);
        var converter = new SplitConverter(new() { ["いま"] = [new("いま", "今")] });
        for (var i = 0; i < 2; i++)
        {
            var k = new Keyboard(history: ordinary, utilityFormats: formats, converter: converter, now: () => new DateTime(2026, 10, 8, 17, 22, 0));
            k.Type("ima ");
            for (var n = 0; n < 30 && k.Showing != "17:22"; n++) k.Press(VirtualKeys.Space);
            Assert.Equal("17:22", k.Showing);
            k.Type("\n");
        }
        Assert.True(ordinary.Get("いま") is null, "時刻の文字列は変換履歴に入らない");
        var next = new Keyboard(utilityFormats: formats, converter: converter, now: () => new DateTime(2026, 10, 8, 18, 5, 0),
            moreCandidates: _ => ["居間"]);
        next.Type("ima ");
        Assert.Equal("今", next.Showing);
        Assert.Equal("18:05", next.Host.View!.Candidates[1]);
        next.Press(VirtualKeys.Space);
        Assert.Equal("18:05", next.Showing, "候補一覧を展開しても2番目");
        Assert.True(!next.Host.View!.Candidates.Contains("17:22"), "古い時刻が出ない");
    }
    [Fact]
    public static void UtilityRanking_KeepsTheFormatWhenTwoFormatsGiveTheSameText()
    {
        // 10 時台は H:mm と HH:mm がどちらも 10:30 になる。HH:mm で打ち続けた人には、9 時台も 09:30 を上げる
        var formats = new ChoiceCounts(null, "ユーティリティ変換の書式の学習データ");
        foreach (var (typed, chosen) in new[] { ("10ji30funn", "10:30"), ("10ji30funn", "10:30"), ("10ji30funn", "10:30"), ("9ji30funn", "09:30"), ("9ji30funn", "09:30") })
        {
            var k = new Keyboard(utilityFormats: formats);
            k.Type(typed + " ");
            for (var n = 0; n < 30 && k.Showing != chosen; n++) k.Press(VirtualKeys.Space);
            Assert.Equal(chosen, k.Showing);
            k.Type("\n");
        }
        var next = new Keyboard(utilityFormats: formats);
        next.Type("9ji30funn ");
        Assert.Equal("09:30", next.Host.View!.Candidates[1]);
    }
    [Fact]
    public static void UtilityRanking_TieKeepsTheCandidateListedFirst()
    {
        // 2 つの書式を同じ回数選んだら、候補の一覧で先に並ぶ候補 (9:30) を上げる。書式の並びの順 (文字のハッシュの順など) では決めない
        var formats = new ChoiceCounts(null, "ユーティリティ変換の書式の学習データ");
        foreach (var chosen in new[] { "9:30", "9:30", "09:30", "09:30" })
        {
            var k = new Keyboard(utilityFormats: formats);
            k.Type("9ji30funn ");
            for (var n = 0; n < 30 && k.Showing != chosen; n++) k.Press(VirtualKeys.Space);
            Assert.Equal(chosen, k.Showing);
            k.Type("\n");
        }
        for (var i = 0; i < 5; i++)
        {
            var next = new Keyboard(utilityFormats: formats);
            next.Type("9ji30funn ");
            Assert.Equal("9:30", next.Host.View!.Candidates[1], $"{i} 回目");
        }
    }
    [Fact]
    public static void UtilityRanking_RelatedTermsAreNeverFirst()
    {
        foreach (var (typed, preferred, related) in new[]
        {
            ("jakushadansei", "弱者男性", "ふにゃオス"),
            ("funyaosu", "ふにゃオス", "弱者男性"),
        })
        {
            var formats = new ChoiceCounts(null, "ユーティリティ変換の書式の学習データ");
            Keyboard Open() => new(utilityFormats: formats, converter: new SplitConverter(new()
            {
                ["じゃくしゃだんせい"] = [new("じゃくしゃだんせい", "弱者男性")],
                ["ふにゃおす"] = [new("ふにゃおす", "ふにゃオス")],
            }));
            for (var i = 0; i < 2; i++)
            {
                var k = Open();
                k.Type(typed + " ");
                Assert.Equal(preferred, k.Showing);
                for (var n = 0; n < 30 && k.Showing != related; n++) k.Press(VirtualKeys.Space);
                Assert.Equal(related, k.Showing);
                k.Type("\n");
            }
            var next = Open();
            next.Type(typed + " ");
            Assert.Equal(preferred, next.Showing);
            Assert.Equal(related, next.Host.View!.Candidates[1]);
        }
    }
    [Fact]
    public static void Now_ChosenTimeIsNotLearned()
    {
        // いま → 17:22 を選んで確定しても覚えない (覚えると、次の いま で古い時刻が最初に出る)
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history, now: () => new DateTime(2026, 10, 8, 17, 22, 0));
        k.Type("ima ");
        var first = k.Showing;
        for (var i = 0; i < 30 && k.Showing != "17:22"; i++) k.Press(VirtualKeys.Space);
        Assert.Equal("17:22", k.Showing, "時刻の候補まで進める");
        k.Type("\n");
        var next = new Keyboard(history: history, now: () => new DateTime(2026, 10, 8, 18, 5, 0));
        next.Type("ima ");
        Assert.Equal(first, next.Showing, "最初の候補は前と同じ (時刻を覚えていない)");
    }
    [Fact]
    public static void Misspelling_KudashiaOffersKudasai()
    {
        var keyboard = new Keyboard();
        keyboard.Type("kudashia");
        Assert.True(keyboard.Host.View?.Suggestion?.Contains("クダサイ", StringComparison.Ordinal) == true, "Tab で直す提案を出す");
        keyboard.Press(VirtualKeys.Tab);
        keyboard.Type("\n");
        Assert.Equal("ください", keyboard.Host.Document);
    }
    [Fact]
    public static void Now_ShowsCurrentTime()
    {
        // #208: いま・なう を変換すると、今の時刻 (17:22 / 17時22分 / 午後5時22分) も候補に出る
        foreach (var keys in new[] { "ima ", "nau " })
        {
            var k = new Keyboard(now: () => new DateTime(2026, 10, 8, 17, 22, 0));
            k.Type(keys);
            var candidates = k.Host.View!.Candidates;
            foreach (var expected in new[] { "17:22", "17時22分", "午後5時22分" })
                Assert.True(candidates.Contains(expected), keys + ": " + string.Join(" ", candidates));
        }
        var morning = new Keyboard(now: () => new DateTime(2026, 10, 8, 9, 5, 0));
        morning.Type("ima ");
        Assert.True(morning.Host.View!.Candidates.Contains("09:05") && morning.Host.View!.Candidates.Contains("午前9時5分"),
            string.Join(" ", morning.Host.View!.Candidates));
        // 日付と曜日つき (2026/10/8 は木曜日)
        var dated = new Keyboard(now: () => new DateTime(2026, 10, 8, 17, 22, 0));
        dated.Type("ima ");
        foreach (var expected in new[] { "2026年10月8日(木) 17時22分", "10月8日(木) 17時22分", "2026/10/08 17:22" })
            Assert.True(dated.Host.View!.Candidates.Contains(expected), string.Join(" ", dated.Host.View!.Candidates));
        // きょう → 今日の日付
        var today = new Keyboard(now: () => new DateTime(2026, 10, 8, 17, 22, 0));
        today.Type("kyou ");
        foreach (var expected in new[] { "2026年10月8日", "2026年10月8日(木)", "10月8日(木)", "2026/10/08", "2026/10/08(木)", "10/8(木)", "2026-10-08", "木曜日", "20261008" })
            Assert.True(today.Host.View!.Candidates.Contains(expected), string.Join(" ", today.Host.View!.Candidates));
        var other = new Keyboard(now: () => new DateTime(2026, 10, 8, 17, 22, 0));
        other.Type("imada ");
        Assert.True(!other.Host.View!.Candidates.Contains("17:22"), "いま だけの文節のとき");
    }
    [Fact]
    public static void BareTimestampNamesStillCommitAsEnglish()
    {
        foreach (var word in new[] { "unix", "epoch" })
        {
            var keyboard = new Keyboard();
            keyboard.Type(word + " ");
            Assert.Equal(word + " ", keyboard.Host.Document, word);
        }
    }
    [Fact]
    public static void UnixTimestampFunctions_WorkInCandidates()
    {
        foreach (var digits in new[] { "1795782215", "1795782215000", "1795782215000000", "1795782215000000000" })
        {
            var k = new Keyboard();
            k.Type($"unix({digits}) ");
            Assert.True(k.Host.View!.Candidates.Contains("2026-11-27T12:23:35Z"), digits);
        }
        var iso = new Keyboard();
        iso.Type("unix(2026-11-27t12:23:35z) ");
        Assert.True(iso.Host.View!.Candidates.Contains("1795782215"), string.Join(", ", iso.Host.View.Candidates));
        // ナノ秒 (9 桁) の時刻と、頭に 0 の付いた秒
        foreach (var args in new[] { "2026-11-27T12:23:35.123456789Z", "2026-11-27T21:23:35.123456789+09:00", "2026-11-27T21:23:35,123456789+09:00", "01795782215" })
        {
            var k = new Keyboard();
            k.Type($"unix({args}) ");
            Assert.True(k.Host.View!.Candidates.Contains("1795782215"), args + ": " + string.Join(", ", k.Host.View.Candidates));
        }

        var now = new DateTime(2026, 11, 27, 12, 23, 35, DateTimeKind.Utc);
        var current = new Keyboard(now: () => now);
        current.Type("iso() ");
        Assert.True(current.Host.View!.Candidates.Contains("2026-11-27T12:23:35Z"), "引数なしは変換を始めた時刻");
    }
    [Fact]
    public static void TypedDate_OffersSlashForms()
    {
        // #294: 打った日付 (10がつ9にち) にも 10/9 の形を候補に出す。いつもの候補 (変換エンジンの結果) は最初のまま。
        // 変換エンジンが 10がつ|9にち に分けても 1 つの文節にまとめる
        var converter = new SplitConverter(new()
        {
            ["10がつ9にち"] = [new("10がつ", "10月"), new("9にち", "9日")],
            ["12がつ25にち"] = [new("12がつ25にち", "12月25日")],
            ["3じ15ふん"] = [new("3じ", "3時"), new("15ふん", "15分")],
        });
        foreach (var (keys, first, expected) in new[]
        {
            ("10gatsu9nichi ", "10月9日", new[] { "10/9", "10/09", "10/9(金)", "10月9日(金)", "2026/10/09", "2026/10/09(金)" }),
            ("12gatsu25nichi ", "12月25日", new[] { "12/25", "12/25(金)" }),
            ("3ji15hun ", "3時15分", new[] { "3:15", "03:15" }),
        })
        {
            var k = new Keyboard(converter: converter, now: () => new DateTime(2026, 10, 8, 17, 22, 0));
            k.Type(keys);
            var candidates = k.Host.View!.Candidates;
            Assert.Equal(first, candidates[0], keys);
            foreach (var form in expected) Assert.True(candidates.Contains(form), keys + ": " + string.Join(" ", candidates));
        }
        // ありえない日付には出さない
        var bad = new Keyboard(converter: new SplitConverter(new() { ["2がつ30にち"] = [new("2がつ30にち", "2月30日")] }), now: () => new DateTime(2026, 10, 8));
        bad.Type("2gatsu30nichi ");
        Assert.True(!bad.Host.View!.Candidates.Any(c => c.Contains('/')), string.Join(" ", bad.Host.View!.Candidates));

        // 選んでも学習しない (次に違う日付を打ったときに邪魔になる)
        var history = new ConversionHistory(null);
        var chosen = new Keyboard(converter: converter, history: history, now: () => new DateTime(2026, 10, 8));
        chosen.Type("10gatsu9nichi ");
        var index = chosen.Host.View!.Candidates.ToList().IndexOf("10/9");
        for (var i = 0; i < index; i++) chosen.Press(VirtualKeys.Space);
        chosen.Press(VirtualKeys.Return);
        Assert.Equal("10/9", chosen.Host.Document);
        Assert.True(history.Get("10がつ9にち") is null, "学習しない");
        // #935: 曜日付きの 10月9日(金) を選んでも学習しない
        var weekday = new Keyboard(converter: converter, history: history, now: () => new DateTime(2026, 10, 8));
        weekday.Type("10gatsu9nichi ");
        var weekdayIndex = weekday.Host.View!.Candidates.ToList().IndexOf("10月9日(金)");
        for (var i = 0; i < weekdayIndex; i++) weekday.Press(VirtualKeys.Space);
        weekday.Press(VirtualKeys.Return);
        Assert.Equal("10月9日(金)", weekday.Host.Document);
        Assert.True(history.Get("10がつ9にち") is null, "曜日付きも学習しない");
    }
    [Fact]
    public static void ElementNames_OfferTheSymbolAndAbridgedAtomicWeight()
    {
        foreach (var (typed, symbol, weight) in new[]
        {
            ("suiso", "H", "H (AW=1.0080)"), ("enso", "Cl", "Cl (AW=35.45)"), ("oganeson", "Og", null),
        })
        {
            var keyboard = new Keyboard();
            keyboard.Type(typed + " ");
            var candidates = keyboard.Host.View!.Candidates;
            Assert.True(candidates[0] != symbol && candidates.Contains(symbol), string.Join(",", candidates));
            if (weight is not null) Assert.True(candidates.Contains(weight), string.Join(",", candidates));
            else Assert.True(!candidates.Any(c => c.Contains("AW=", StringComparison.Ordinal)), string.Join(",", candidates));
        }
    }
    [Fact]
    public static void Candidates_IncludeWordsMozcCannotOffer()
    {
        // 誤記の読み (MISSPELLED) は Mozc に渡さないので、補助辞書が助詞付きの文節にも足す
        var k = new Keyboard();
        k.Type("katide ");
        Assert.True(k.Host.View!.Candidates.Contains("ガチで"), string.Join(",", k.Host.View.Candidates));
        var extra = CandidateDictionary.Load(null);
        Assert.True(extra.Lookup("おんげー").Contains("音ゲー"), "おんげー → 音ゲー");
        Assert.True(extra.Lookup("すこんぶ").Contains("すこん部"), "すこんぶ → すこん部");
        Assert.True(extra.Lookup("いんゆめ").Contains("淫夢"), "いんゆめ → 淫夢");
    }
    [Fact]
    public static void CandidateDictionary_MergedClausesKeepZenzaiAttribution()
    {
        var candidates = new CandidateDictionary();
        candidates.Add("つるまきまき", ["弦巻マキ"]);
        foreach (var zenzai in new[] { true, false })
        {
            var converter = new SplitConverter(new()
            {
                ["つるまきまき"] = [new("つるまき", "ツルマキ", zenzai), new("まき", "マキ", zenzai)],
            });
            var session = new TestSession(() => new Settings { LiveConversion = false }, converter,
                new CompositionServices { Candidates = candidates });
            var view = SessionFacadeTests.Type(session, "tsurumakimaki ")[^1].View!;

            Assert.Equal("ツルマキマキ", view.Candidates[view.SelectedIndex]);
            Assert.Equal(zenzai ? "Zenzai" : null, view.ContextHint);
            Assert.Equal(zenzai ? CandidateNote.Zenzai : CandidateNote.None, view.Notes?[view.SelectedIndex] ?? CandidateNote.None);

            var dictionaryIndex = view.Candidates.ToList().IndexOf("弦巻マキ");
            Assert.True(dictionaryIndex >= 0, "補助辞書の候補が出る");
            Assert.True(view.Notes?[dictionaryIndex] is not CandidateNote.Zenzai, "補助辞書の候補に Zenzai の注記は付けない");
        }
    }
    [Fact]
    public static void Loanwords_OfferLatinSpelling()
    {
        // リナックス を変換しても Linux が出なかった
        var dictionary = CandidateDictionary.Load(null);
        Assert.True(dictionary.Lookup("りなっくす").Contains("Linux"), "リナックス → Linux");
        Assert.True(dictionary.Lookup("りなっくすで").Contains("Linuxで"), "助詞が付いても");
        Assert.True(dictionary.Lookup("じゃばすくりぷと").Contains("JavaScript"), "ジャバスクリプト → JavaScript");
        // JMdict に無い社名 (brands.txt)
        Assert.True(dictionary.Lookup("しゃおみ").Contains("Xiaomi"), "しゃおみ → Xiaomi");
        Assert.True(dictionary.Lookup("でぃすこーど").Contains("Discord"), "ディスコード → Discord");
    }
    [Fact]
    public static void DictionaryAdditions_CandidatesAndBrandNames()
    {
        // #1651: 変換の候補に出す語
        Assert.True(CandidateDictionary.Load(null).Lookup("おしのこ").Contains("推しの子"), "#1651 おしのこ");

        // #1548・#1490・#1460: 読みで英字の名前を出す
        Assert.True(Predictor.PredictEnglishNames("ぜんざい").Contains("Zenzai"), "#1548 ぜんざい");
        Assert.True(Predictor.PredictEnglishNames("あずーきー").Contains("azooKey"), "#1548 あずーきー");
        Assert.True(Predictor.PredictEnglishNames("もずきー").Contains("Mozkey"), "#1548 もずきー");
        Assert.True(Predictor.PredictEnglishNames("えくすぷろーらー").Contains("explorer"), "#1490 えくすぷろーらー");
        Assert.True(Predictor.PredictEnglishNames("さいき").Contains("PSYQUI"), "#1460 さいき");
    }
    [Fact]
    public static void EllipsisIsOfferedForTententenReading()
    {
        Assert.True(CandidateDictionary.Load(null).Lookup("てんてんてん").Contains("…"), "てんてんてん → …");
        var k = new Keyboard();
        k.Type("tenntenntenn");
        k.Press(VirtualKeys.Space);
        Assert.True(k.Host.View!.Candidates.Contains("…"), string.Join(",", k.Host.View.Candidates));
    }
    [Fact]
    public static void NamedSymbolsAreAvailableAsConversionCandidates()
    {
        foreach (var (raw, reading, symbol) in new[] {
            ("sanntenn", "さんてん", "…"),
            ("sanntennri-da-", "さんてんりーだー", "…"),
            ("sanntennri-da", "さんてんりーだ", "…"),
            ("namidassyu", "なみだっしゅ", "〜"),
            ("koronn", "ころん", "："),
            ("surassyu", "すらっしゅ", "／"),
        })
        {
            Assert.True(CandidateDictionary.Load(null).LookupWords(reading).Contains(symbol), reading + " → " + symbol);
            var k = new Keyboard();
            k.Type(raw);
            k.Press(VirtualKeys.Space);
            Assert.True(k.Host.View!.Candidates.Contains(symbol), raw + ": " + string.Join(",", k.Host.View.Candidates));
        }
    }
    [Fact]
    public static void NamedGreekLettersPreserveKanaCandidates()
    {
        foreach (var (keys, kana, uppercase, lowercase) in new[]
        {
            ("omega", "おめが", "Ω", "ω"),
            ("epushiron", "えぷしろん", "Ε", "ε"),
            ("kaiwo", "かいを", "Χを", "χを"),
        })
        {
            var k = new Keyboard();
            k.Type(keys + " ");
            var candidates = k.Host.View!.Candidates.ToList();
            var kanaIndex = candidates.IndexOf(kana);
            Assert.True(kanaIndex >= 0 && candidates.IndexOf(uppercase) > kanaIndex && candidates.IndexOf(lowercase) > kanaIndex,
                keys + ": " + string.Join(", ", candidates));
        }
    }
    [Fact]
    public static void SymbolConversionOffersEllipsisWithoutChangingLiteralPunctuation()
    {
        var k = new Keyboard();
        k.Type("...");
        k.Press(VirtualKeys.Space);
        Assert.True(k.Host.View!.Candidates.Contains("…"), string.Join(",", k.Host.View.Candidates));
        Assert.True(k.Host.View.Candidates.Contains("..."), "打ったままのピリオドも残す");
        var literal = new Keyboard();
        literal.Type("...\n");
        Assert.Equal("...", literal.Host.Document);
    }
    [Fact]
    public static void ReportedWords_AreCandidates()
    {
        var candidates = CandidateDictionary.Load(null);
        foreach (var reading in new[] { "すきじご", "すきじがたり", "すきじかたり", "すきじがた" })
            Assert.True(candidates.Lookup(reading).Contains("隙自語"), reading);

        // 報告 (#968): かんそうりつ の候補に 乾燥率
        Assert.True(CandidateDictionary.Load(null).Lookup("かんそうりつ").Contains("乾燥率"), "かんそうりつ → 乾燥率");
        Assert.True(CandidateDictionary.Load(null).Lookup("ぶるあか").Contains("ブルーアーカイブ"), "ぶるあか → ブルーアーカイブ (#1106)");
        Assert.True(CandidateDictionary.Load(null).Lookup("ー＞").Contains("→"), "ー＞ → → (#1135)");
        Assert.True(CandidateDictionary.Load(null).Lookup("みかんせい").Contains("蜜柑星"), "みかんせい → 蜜柑星 (#1155)");
        Assert.True(CandidateDictionary.Load(null).Lookup("ぶいすぽ").Contains("ぶいすぽっ！"), "ぶいすぽ → ぶいすぽっ！ (#1286)");
    }
    [Fact]
    public static void Punctuation_WidthNotes()
    {
        // #1217: 、 と ､ が両方候補にあっても、ピリオド・カンマと違って全角・半角の注記が無く見分けられなかった
        foreach (var (typed, full, half) in new[] { (", ", "、", "､"), (". ", "。", "｡") })
        {
            var k = new Keyboard();
            k.Type(typed);
            var view = k.Host.View!;
            var candidates = view.Candidates.ToList();
            Assert.Equal(CandidateNote.FullWidth, view.Notes?[candidates.IndexOf(full)], typed + string.Join(",", candidates));
            Assert.Equal(CandidateNote.HalfWidth, view.Notes?[candidates.IndexOf(half)], typed + string.Join(",", candidates));
        }
        // かなには半角カタカナの候補が必ずあるので、注記を付けない
        Assert.Equal(CandidateNote.None, ClauseCandidates.WidthNote(["ア", "ｱ"], "ア"));
        Assert.Equal(CandidateNote.None, ClauseCandidates.WidthNote(["ア", "ｱ"], "ｱ"));
        Assert.Equal(CandidateNote.HalfWidth, ClauseCandidates.WidthNote(["＃", "#"], "#"));
        // 選択した文字を囲んだ括弧も、カギ括弧の全角・半角を見分ける
        Assert.Equal(CandidateNote.FullWidth, ClauseCandidates.WidthNote(["「選択」", "｢選択｣", "『選択』"], "「選択」"));
        Assert.Equal(CandidateNote.HalfWidth, ClauseCandidates.WidthNote(["「選択」", "｢選択｣", "『選択』"], "｢選択｣"));
        Assert.Equal(CandidateNote.None, ClauseCandidates.WidthNote(["「選択」", "｢選択｣", "『選択』"], "『選択』"));
        // 選択した文字の中の句読点・全角の英字は、括弧の幅と関係ない
        Assert.Equal(CandidateNote.HalfWidth, ClauseCandidates.WidthNote(["（今日は、ＡＢ）", "(今日は、ＡＢ)"], "(今日は、ＡＢ)"));
    }
    [Fact]
    public static void Symbols_HalfWidthCandidate()
    {
        // 報告: Space を続けて押して、記号も半角で出せるように。
        var k = new Keyboard();
        k.Type("( ");
        Assert.True(k.Host.View!.Candidates.Contains("("), "（ の候補に ( がある: " + string.Join(",", k.Host.View.Candidates));
    }
    [Fact]
    public static void Candidates_ExpandWithWindowsCandidates()
    {
        var k = new Keyboard(moreCandidates: reading => reading == "かわ" ? ["川", "皮", "河", "革"] : []);
        k.Type("kawa");
        Assert.True(k.Host.View!.Candidates.Count == 0, "打っている間は候補を取りに行かない");
        // 報告: Space を 1 回押しただけでは候補が一部しか出ず、選び間違えやすい。最初から一覧をすべて出す。
        k.Type(" ");
        Assert.Equal("川", k.Host.View!.Clauses![0]);
        Assert.True(k.Host.View.Candidates.Contains("河") && k.Host.View.Candidates.Contains("革"), string.Join(",", k.Host.View.Candidates));
        k.Type(" ");
        Assert.Equal("皮", k.Host.View!.Clauses![0], "次の候補");
    }
    [Fact]
    public static void Candidates_GoConvertShowsEngineCandidates()
    {
        // #1015・#1088: go の候補が go ご だけで、語 碁 後 が出ない。go は英単語として見えるので、Space は英字で確定し、変換キーで ご を変換する
        var k = new Keyboard(moreCandidates: reading => reading == "ご" ? ["後", "語", "碁"] : []);
        k.Type("go");
        k.Press(VirtualKeys.Convert);
        Assert.True(k.Host.View!.Candidates.Take(4).SequenceEqual(["ご", "後", "語", "碁"]), string.Join(",", k.Host.View.Candidates));
        Assert.True(k.Host.View.Candidates.Contains("go"), "打ったままの英字も候補に残す: " + string.Join(",", k.Host.View.Candidates));
    }
    [Fact]
    public static void HalfWidth_IsKeptAfterConversion()
    {
        Assert.Equal("sだけが", TextChars.NormalizeHalfWidth("ｓだけが", "sだけが"));
        Assert.Equal("2025年", TextChars.NormalizeHalfWidth("２０２５年", "2025ねん"));
        Assert.Equal("ＡＢＣ", TextChars.NormalizeHalfWidth("ＡＢＣ", "えーびーしー"), "読みに英数字が無ければ全角のまま");
    }
    [Fact]
    public static void TypedSymbols_StayAfterConversion()
    {
        // #519 #1669: 変換エンジン・Mozc の学習が記号を別の文字にしても、かなと一緒に打った記号は打ったときの文字 (KeyReader) のまま
        foreach (var split in new[] { true, false })
        {
            foreach (var (keys, expected) in new[]
            {
                ("reibunn?", "例文？"), ("omosiroine!nihongo?", "面白いね！日本語？"), ("nihongo(reibunn)", "日本語(例文)"),
                ("[kyouha", "「今日は"), ("kyouha]", "今日は」"), ("watasiha,", "私は、"),
            })
            {
                var name = $"{keys} (split: {split})";
                var live = new Keyboard(live: true, converter: new SymbolChangingConverter(split));
                live.Type(keys);
                Assert.Equal(expected, live.Showing, name + ": ライブ変換");
                live.Type("\n");
                Assert.Equal(expected, live.Host.Document, name + ": ライブ変換のまま確定");

                var space = new Keyboard(converter: new SymbolChangingConverter(split));
                space.Type(keys + " ");
                Assert.Equal(expected, space.Showing, name + ": Space で変換");
            }
        }
    }
    [Fact]
    public static void TypedSymbols_LearnedChoiceStaysOnSymbolOnlyInput()
    {
        // 記号だけを変換して選んだ候補 (？ → ⁉) は覚えて、次に記号だけを変換したときに出す (#672)。かなと一緒に打った ？ は ？ のまま (#519)
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history, moreCandidates: reading => reading == "?" ? ["？", "⁉"] : []);
        k.Type("? ");
        for (var i = 0; i < 10 && k.Host.View!.Candidates[k.Host.View.SelectedIndex] != "⁉"; i++) k.Press(VirtualKeys.Space);
        k.Press(VirtualKeys.Return);
        Assert.Equal("⁉", k.Host.Document);
        Assert.Equal("⁉", history.Get("?"), "記号だけの文節で選んだ候補は、打った半角の読みで覚える");

        var again = new Keyboard(history: history);
        again.Type("? ");
        Assert.Equal("⁉", again.Showing, "記号だけを変換すると覚えた候補");

        var live = new Keyboard(live: true, history: history, converter: new SymbolChangingConverter(split: true));
        live.Type("reibunn?");
        Assert.Equal("例文？", live.Showing, "かなと一緒に打った記号は覚えた候補にしない");
    }
    [Fact]
    public static void MathWordSymbolFromEngine_IsNotLearned()
    {
        // #293: 3かける4 の × は変換エンジン (Mozc) の候補から選ぶ。選んでも覚えない (覚えると 電話をかける まで × になる)
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history, moreCandidates: reading => reading == "かける" ? ["×"] : []);
        k.Type("kakeru ");
        for (var i = 0; i < 20 && k.Host.View!.Candidates[k.Host.View.SelectedIndex] != "×"; i++) k.Press(VirtualKeys.Space);
        k.Press(VirtualKeys.Return);
        Assert.Equal("×", k.Host.Document);
        Assert.True(history.Get("かける") is null, "記号を選んでも学習しない");
    }
    [Fact]
    public static void NameVariantKanji_AreOfferedByName()
    {
        // 変換エンジンの辞書に無い異体字を、字の呼び名で出し、選んだら確定できる (𠮷 は UTF-16 で 2 単位)
        foreach (var (typed, variant) in new[] { ("tutiyosi ", "𠮷"), ("hasigodaka ", "髙"), ("tatusaki ", "﨑") })
        {
            var k = new Keyboard();
            k.Type(typed);
            var candidates = k.Host.View!.Candidates.ToList();
            Assert.True(candidates.Contains(variant), typed + ": " + string.Join(" ", candidates));
            for (var i = 0; i < candidates.Count && k.Host.View!.Candidates[k.Host.View.SelectedIndex] != variant; i++) k.Press(VirtualKeys.Space);
            k.Press(VirtualKeys.Return);
            Assert.Equal(variant, k.Host.Document);
        }
    }
    [Fact]
    public static void WiWe_OfferOldKana()
    {
        var k = new Keyboard();
        k.Type("wisuki- ");
        var candidates = k.Host.View!.Candidates;
        Assert.True(candidates.Contains("ゐすきー") && candidates.Contains("ヰスキー"), string.Join(",", candidates));
        k = new Keyboard();
        k.Type("uisuki- ");
        Assert.True(!k.Host.View!.Candidates.Any(c => c.Contains('ゐ') || c.Contains('ヰ')), "ui で打ったら出さない");
        foreach (var (typed, old) in new[] { ("kowi ", "こゐ") })
        {
            k = new Keyboard();
            k.Type(typed);
            Assert.True(k.Host.View?.Candidates.Contains(old) == true, typed + ": " + string.Join(",", k.Host.View?.Candidates ?? []));
        }
    }
    [Fact]
    public static void Translations_AreOfferedAfterJapanese()
    {
        // アイデア: 「ふくざつな」を変換したら complex / complicated も候補に。な が付くなら な形容詞 の訳を先に。
        var dictionary = TranslationDictionary.Parse("川\tn\triver,stream\n複雑\tn\tcomplexity\n複雑\tna\tcomplex,complicated");
        Assert.Equal("complex,complicated,complexity", string.Join(",", dictionary.Lookup("複雑な", "ふくざつな")));
        Assert.Equal("complexity,complex,complicated", string.Join(",", dictionary.Lookup("複雑", "ふくざつ")));
        Assert.Equal(0, dictionary.Lookup("川べり", "かわべり").Count, "語の後ろが助詞などでなければ出さない");

        var history = new ChoiceCounts(null, "英訳の学習データ");
        IReadOnlyList<string> Convert()
        {
            var k = new Keyboard(translations: dictionary, translationHistory: history);
            k.Type("kawa ");
            var view = k.Host.View!;
            var index = view.Candidates.ToList().IndexOf("river");
            Assert.True(index >= 0, "英訳の候補がある");
            Assert.Equal(CandidateNote.Translation, view.Notes![index], "並べ替え後も英訳の注記が追従する");
            return view.Candidates;
        }
        var k = new Keyboard(translations: dictionary, translationHistory: history);
        k.Type("kawa ");
        var view = k.Host.View!;
        var index = view.Candidates.ToList().IndexOf("river");
        Assert.True(index > 0 && view.Candidates[0] == "川", "英訳は日本語の候補の後ろ: " + string.Join(",", view.Candidates));
        Assert.Equal(CandidateNote.Translation, view.Notes![index]);
        for (var i = 0; i < index; i++) k.Press(VirtualKeys.Space);
        k.Press(VirtualKeys.Return);
        Assert.Equal("river", k.Host.Output.Single());

        // 学習は弱め: 1 回選んでも 1 番目にはしない。2 回選んだら 2 番目。
        Assert.Equal("川", Convert()[0], "1 回では 1 番目にしない");
        history.Remember("かわ", "river");
        Assert.Equal("川,river", string.Join(",", Convert().Take(2)), "2 回選んだら 2 番目");
    }
    private static void ShiftSpace(Keyboard k)
    {
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Space);
        k.Key(VirtualKeys.LShift, up: true);
    }
    [Fact]
    public static void EnglishWord_KatakanaSpellingIsACandidate()
    {
        // 英語と判定した語の変換の候補に、カタカナ表記を出す。英字が最初の候補のまま (Space では今までどおり英字で確定する)
        var space = new Keyboard();
        space.Type("export ");
        Assert.Equal("export ", space.Host.Document);

        var k = new Keyboard { SeparateKeyRoles = true };
        k.Type("application ");
        Assert.Equal("application", k.Host.View!.Candidates[0]);
        Assert.True(k.Host.View.Candidates.Contains("アプリケーション"), string.Join(" ", k.Host.View.Candidates));

        // Shift+Space (日本語を先に) でも、ローマ字として読めない語は英字が先で、カタカナ表記は最後
        var shift = new Keyboard();
        shift.Type("export");
        ShiftSpace(shift);
        Assert.Equal("export", shift.Host.View!.Candidates[0]);
        Assert.Equal("エクスポート", shift.Host.View.Candidates[^1]);
    }
    [Fact]
    public static void EnglishWord_KatakanaSpellingKeepsRomajiCandidatesFirst()
    {
        // ローマ字として読める語 (game → がめ) は、読んだ候補を今までどおり出し、カタカナ表記 (ゲーム) はその後ろ
        var k = new Keyboard { SeparateKeyRoles = true };
        k.Type("game ");
        var candidates = k.Host.View!.Candidates.ToList();
        Assert.Equal("game", candidates[0]);
        Assert.True(candidates.IndexOf("がめ") >= 0 && candidates.IndexOf("がめ") < candidates.IndexOf("ゲーム"), string.Join(" ", candidates));
    }
    [Fact]
    public static void EnglishWord_ChoosingKatakanaSpellingDoesNotMakeItJapanese()
    {
        // カタカナ表記を選んで確定しても、その英単語を日本語として覚えない (覚えると次から export が えxぽrt になる)
        var languages = new LanguageMemory(null);
        var k = new Keyboard(languages: languages);
        k.Type("export");
        ShiftSpace(k);
        var katakana = k.Host.View!.Candidates.ToList().IndexOf("エクスポート");
        for (var i = 0; i < katakana; i++) k.Press(VirtualKeys.Space);
        k.Type("\n");
        Assert.Equal("エクスポート", k.Host.Output.Single());
        Assert.Empty(languages.Entries());
        k.Type("export\n");
        Assert.Equal("export", k.Host.Output.Last());

        // ローマ字として読んだ候補 (camera → カメラ) を選んだら、今までどおり日本語として覚える
        var camera = new Keyboard(languages: languages);
        camera.Type("camera");
        ShiftSpace(camera);
        var index = camera.Host.View!.Candidates.ToList().IndexOf("カメラ");
        for (var i = 0; i < index; i++) camera.Press(VirtualKeys.Space);
        camera.Type("\n");
        Assert.Equal("カメラ", camera.Host.Output.Single());
        Assert.Single(languages.Entries());
    }

    [Fact]
    public static void Issue1122_EnglishAndJapaneseReadingsAreBothCandidates()
    {
        // midika は 身近 とも midi|か とも読める。日本語の候補と、英単語で区切った候補の両方を出す
        var k = new Keyboard();
        k.Type("midika");
        Assert.Equal("みぢか", k.Showing);
        k.Press(VirtualKeys.Space);
        Assert.Equal("身近", k.Host.View!.Candidates[0], string.Join(" ", k.Host.View!.Candidates));
        Assert.True(k.Host.View!.Candidates.Contains("midiか"), string.Join(" ", k.Host.View!.Candidates));

        // みぢか に続く形 (midi|かも) も、かなで見えたまま Space で英単語で区切った形を選べる
        var j = new Keyboard();
        j.Type("midikamo");
        Assert.Equal("みぢかも", j.Showing);
        j.Press(VirtualKeys.Space);
        Assert.True(j.Host.View!.Candidates.Contains("midiかも"), string.Join(" ", j.Host.View!.Candidates));

        // みぢか|くに|ん は日本語として読めない (ん は名詞の後ろに付かない) ので、midi|かくにん で見える
        var m = new Keyboard();
        m.Type("midikakuninn");
        Assert.Equal("midiかくにん", m.Showing);
    }

    [Fact]
    public static void Issue545_ExclamationOffersBangBangEmoji()
    {
        var k = new Keyboard();
        k.Type("! ");
        Assert.True(k.Host.View!.Candidates.Contains("‼️"), string.Join(" ", k.Host.View.Candidates));
    }

    [Fact]
    public static void Issue231_ImeOffersIme()
    {
        // #231: いめ を変換すると IME が候補に出る。ローマ字の ime は英単語なので、読みの候補で確かめる
        Assert.True(CandidateDictionary.Load(null).Lookup("いめ").Contains("IME"), "いめ → IME");
    }

    [Fact]
    public static void Issue1650_DomainWordsComeFromMozcOrder()
    {
        // #1650: 分野の辞書の語は Mozc のデータに入れ、Mozc の候補の順 (同じ読みの Mozc の語より後ろ) で出す。
        // 候補辞書が同じ語を足すと、Mozc の語より前 (最初の候補のすぐ後ろ) に入る (きょう → 京・恭 が ひらがな より前に出ていた)
        var dictionary = CandidateDictionary.Load(null);
        Assert.DoesNotContain("会津加納駅", dictionary.LookupWords("あいづかのうえき"));
        Assert.Empty(dictionary.LookupWords("きょう"));
        // Mozc のデータに入らない語 (英字の語) は候補辞書が足す
        Assert.Contains("Xiaomi", dictionary.LookupWords("しゃおみ"));
    }

    [Fact]
    public static void Issue409_TanomeOffersBirthdaySlang()
    {
        var dictionary = CandidateDictionary.Load(null);
        Assert.True(dictionary.Lookup("たんおめ").Contains("誕おめ"), "たんおめ → 誕おめ");
    }

    /// <summary>さいき を 再起 にする変換エンジン (issue #1681)。</summary>
    private sealed class SaikiConverter : TestConverter
    {
        public override string? Convert(string hiragana, string? before) => hiragana == "さいき" ? "再起" : null;

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) =>
            hiragana == "さいき" ? [new("さいき", "再起")] : null;
    }

    [Fact]
    public static void Issue1681_DictionaryWordsComeBeforeTheEngineCandidates()
    {
        // #1681: 変換エンジンが知っている読みでは、同梱の辞書の語 (PSYQUI) が変換エンジンの候補の後ろ (58 件中 51 番目) に並んでいた。
        // 最初の候補 (変換エンジンの答え) は変えず、その次に辞書の語、そのあとに変換エンジンの候補を並べる
        string[] engine = ["再帰", "最期", "才気", "佐伯", "催奇", "祭器", "才木", "再期", "細期", "斎木"];
        var k = new Keyboard(converter: new SaikiConverter(), moreCandidates: reading => reading == "さいき" ? engine : []);
        k.Type("saiki ");
        var candidates = k.Host.View!.Candidates;
        Assert.Equal("再起", candidates[0], "最初の候補は変換エンジンの答え");
        Assert.Equal("PSYQUI", candidates[1], string.Join(" ", candidates));
        Assert.Equal("再帰", candidates[2], "変換エンジンの候補は辞書の語の次から");
    }

    [Fact]
    public static void Issue1737_SegmentationAlternativesAreSentenceCandidates()
    {
        // botto は bot|と とも ぼっと とも読める。英日の区切りの案ごとの文を、文全体の 1 つの文節の候補にする
        var k = new Keyboard();
        k.Type("botto ");
        Assert.Equal("botと", string.Join("|", k.Host.View!.Clauses!));
        Assert.True(k.Host.View.Candidates.Contains("ぼっと"), string.Join(" ", k.Host.View.Candidates));
        while (string.Concat(k.Host.View!.Clauses!) != "ぼっと") k.Type(" ");
        k.Type("\n");
        Assert.Equal("ぼっと", k.Host.Output.Single());
    }

    [Fact]
    public static void Issue1737_ArrowSplitsSelectedAlternativeIntoClauses()
    {
        // → / ← で、選んでいる案の文節に分けて、文節ごとに選び直せる
        var k = new Keyboard();
        k.Type("botto ");
        k.Press(VirtualKeys.Right);
        Assert.Equal("bot|と", string.Join("|", k.Host.View!.Clauses!));
        Assert.Equal(1, k.Host.View.SelectedClause);

        var j = new Keyboard();
        j.Type("botto ");
        while (string.Concat(j.Host.View!.Clauses!) != "ぼっと") j.Type(" ");
        j.Press(VirtualKeys.Left);
        Assert.Equal("ぼっと", string.Join("|", j.Host.View!.Clauses!));
        j.Type("\n");
        Assert.Equal("ぼっと", j.Host.Output.Single());
    }

    [Fact]
    public static void Issue1737_EnglishEndingShowsAlternativesWithShiftSpace()
    {
        // 英単語で終わる入力は、Space では今までどおり確定して空白を入れる。Shift+Space で変換すると区切りの案を出す
        var space = new Keyboard();
        space.Type("kyouhaMake ");
        Assert.Equal("きょうはMake ", space.Host.Document);

        var k = new Keyboard();
        k.Type("kyouhaMake");
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Space);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.True(k.Host.View!.Candidates.Contains("今日は負け"), string.Join(" ", k.Host.View.Candidates));
    }

    /// <summary>Zenzai を使える変換エンジンの代わり。Zenzai にも頼む依頼と頼まない依頼 (<see cref="ConversionRequest.Zenzai"/>) の読みを記録する。</summary>
    private sealed class RecordingStandaloneConverter : IKanjiConverter
    {
        private readonly FakeConverter _inner = new();
        public List<string> WithZenzai { get; } = [];
        public List<string> WithoutZenzai { get; } = [];

        public IReadOnlyList<ConversionClause>? Convert(ConversionRequest request)
        {
            (request.Zenzai != ZenzaiUse.MozcOnly ? WithZenzai : WithoutZenzai).Add(request.Hiragana);
            return _inner.Convert(request);
        }

        // 控えを見るだけの問い合わせは、頼んだ読みに数えない
        public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request) => _inner.Cached(request);
    }

    [Fact]
    public static void Issue1737_OtherAlternativesDoNotAskZenzai()
    {
        // Zenzai は最後に頼まれた 1 件だけを裏で処理するので、2 番目以降の区切りの案 (きょうはぼっと) は Zenzai に頼まない。
        // いちばん良い案 (今日は|bot|と) の日本語は、今までどおり Zenzai に頼む
        var converter = new RecordingStandaloneConverter();
        var k = new Keyboard(converter: converter);
        k.Type("kyouhabotto ");
        Assert.True(k.Host.View!.Candidates.Contains("きょうはぼっと"), string.Join(" ", k.Host.View.Candidates));
        Assert.True(converter.WithZenzai.Contains("きょうは"), string.Join(" ", converter.WithZenzai));
        Assert.True(!converter.WithZenzai.Contains("きょうはぼっと"), string.Join(" ", converter.WithZenzai));
        Assert.True(converter.WithoutZenzai.Contains("きょうはぼっと"), string.Join(" ", converter.WithoutZenzai));
    }

    [Fact]
    public static void Issue1737_NoKanaAlternativeWithUnreadableLetters()
    {
        // ローマ字として読めない英字が残る読み (google → ごおgぇ) は日本語の案にならないので、すべてかなの案は出さない
        var k = new Keyboard();
        k.Type("kyouhagooglede ");
        Assert.True(!k.Host.View!.Candidates.Any(c => c.Contains("ごお", StringComparison.Ordinal)), string.Join(" ", k.Host.View.Candidates));
    }

    [Fact]
    public static void Issue1737_SingleClauseAlternativeKeepsItsCandidates()
    {
        // sushi は 英語 / すし の 1 文節ずつの案。文全体の候補の後ろに、それぞれの文節の候補 (スシ) も並べて、選んで確定できる
        var k = new Keyboard();
        k.Type("sushi ");
        Assert.True(k.Host.View!.Candidates.Contains("sushi"), string.Join(" ", k.Host.View.Candidates));
        Assert.True(k.Host.View.Candidates.Contains("スシ"), string.Join(" ", k.Host.View.Candidates));
        while (string.Concat(k.Host.View!.Clauses!) != "スシ") k.Type(" ");
        k.Type("\n");
        Assert.Equal("スシ", k.Host.Output.Single());
    }
}
