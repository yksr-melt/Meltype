// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Utility;
using Meltype.Conversion;
using Meltype.Conversion.Engines;
using Meltype.Input;
using Meltype.Learning;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

public static class UtilityConversionTests
{
    private static readonly DateTime Tuesday = new(2026, 11, 10, 20, 5, 0);

    /// <summary>決めた文節に区切る変換エンジン。</summary>
    private sealed class SplitConverter(Dictionary<string, ConversionClause[]> clauses) : TestConverter
    {
        private readonly FakeConverter _inner = new();
        public override string? Convert(string hiragana, string? before) => ConvertClauses(hiragana, before) is { } parts ? string.Concat(parts.Select(c => c.Text)) : _inner.Convert(hiragana, before);
        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) =>
            clauses.TryGetValue(hiragana, out var result) ? result : _inner.ConvertClauses(hiragana, before);

    }

    /// <summary>変換して、候補の一覧を広げてから text を選んで確定する。</summary>
    private static void Choose(Keyboard k, string typed, string text)
    {
        k.Type(typed + " ");
        k.Press(VirtualKeys.Space);
        var index = k.Host.View!.Candidates.ToList().IndexOf(text);
        Assert.True(index >= 0, $"{typed} の候補に {text}: " + string.Join(",", k.Host.View.Candidates));
        k.SelectCandidate(index);
        k.Press(VirtualKeys.Return);
    }

    [Fact]
    public static void EveryConversionIsListed()
    {
        var types = typeof(IUtilityConversion).Assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(IUtilityConversion).IsAssignableFrom(t));
        foreach (var type in types)
            Assert.True(UtilityConversions.All.Any(c => c.GetType() == type), $"{type.Name} が UtilityConversions.All に無い");
        var functions = typeof(IFunctionConversion).Assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(IFunctionConversion).IsAssignableFrom(t));
        foreach (var type in functions)
            Assert.True(UtilityConversions.Functions.Any(c => c.GetType() == type), $"{type.Name} が UtilityConversions.Functions に無い");
    }

    private static IEnumerable<string> FunctionCandidates(string raw)
    {
        var settings = new Meltype.Config.Settings();
        return UtilityConversions.Parse(raw, settings)?.Invoke(new UtilityContext(settings, Tuesday, () => null, () => null, null, () => null, null)).Select(c => c.Text) ?? [];
    }

    [Fact]
    public static void ThisYear_OffersProgressAndDaysLeft()
    {
        Assert.Equal("2026年|令和8年|今年は94.2%経過|今年は残り21日", string.Join("|", YearProgressConversion.Candidates(new DateTime(2026, 12, 11, 15, 0, 0))));
        Assert.Equal("2027年|令和9年|今年は0.0%経過|今年は残り365日", string.Join("|", YearProgressConversion.Candidates(new DateTime(2027, 1, 1))));
        // 閏年の大晦日は 366 日のうち 365 日が過ぎた (切り捨てるので 100.0% にしない)
        Assert.Equal("2028年|令和10年|今年は99.7%経過|今年は残り1日", string.Join("|", YearProgressConversion.Candidates(new DateTime(2028, 12, 31, 23, 59, 0))));
        Assert.Equal("令和元年", EraConversion.LatestEraYear(2019));
        var k = new Keyboard(now: () => Tuesday);
        k.Type("kotosi ");
        k.Press(VirtualKeys.Space);
        Assert.True(k.Host.View!.Candidates.Contains("今年は残り52日"), string.Join(",", k.Host.View.Candidates));
    }

    [Fact]
    public static void Dice_RollsOnceForTheConversion()
    {
        var random = new Random(1);
        for (var i = 0; i < 100; i++)
        {
            var candidates = DiceConversion.Roll("2d6", random)!;
            var total = int.Parse(candidates[0], System.Globalization.CultureInfo.InvariantCulture);
            var rolls = candidates[1]["2d6 = ".Length..candidates[1].LastIndexOf(" = ", StringComparison.Ordinal)].Split(" + ").Select(int.Parse).ToList();
            Assert.True(total is >= 2 and <= 12 && rolls.Count == 2 && rolls.All(r => r is >= 1 and <= 6) && rolls.Sum() == total, string.Join(" / ", candidates));
            Assert.EndsWith(" = " + candidates[0], candidates[1], StringComparison.Ordinal);
        }
        Assert.Matches("^1D100 = [0-9]+$", DiceConversion.Roll("1D100", random)![1]);
        foreach (var raw in new[] { "0d6", "1d0", "101d6", "1d10001", "d6", "2d", "2d6+3", "2x6", "２d6" })
            Assert.True(DiceConversion.Roll(raw, random) is null, raw);

        var k = new Keyboard();
        k.Type("3d20");
        k.Press(VirtualKeys.Convert);
        var shown = k.Host.View!.Candidates.ToList();
        Assert.Equal("3d20", shown[0], "打った英字の候補が先");
        var detail = shown.Single(c => c.StartsWith("3d20 = ", StringComparison.Ordinal));
        k.Press(VirtualKeys.Space);
        Assert.True(k.Host.View!.Candidates.Contains(detail), "候補を動かしても振り直さない");
    }

    [Fact]
    public static void Omikuji_ChangesAt4AmAndStaysTheSameUntilThen()
    {
        var evening = OmikujiConversion.Draw(new DateTime(2026, 12, 11, 4, 0, 0));
        Assert.Equal(evening, OmikujiConversion.Draw(new DateTime(2026, 12, 11, 22, 0, 0)));
        Assert.Equal(evening, OmikujiConversion.Draw(new DateTime(2026, 12, 12, 3, 59, 0)), "4 時までは前の日のおみくじ");
        Assert.StartsWith("【", evening, StringComparison.Ordinal);
        // 日によって運勢が変わる
        var fortunes = Enumerable.Range(0, 60).Select(d => OmikujiConversion.Draw(new DateTime(2026, 1, 1, 12, 0, 0).AddDays(d))).Select(t => t[..t.IndexOf('】', StringComparison.Ordinal)]).Distinct().Count();
        Assert.True(fortunes >= 5, fortunes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var k = new Keyboard(now: () => new DateTime(2026, 12, 11, 22, 0, 0));
        k.Type("omikuji ");
        k.Press(VirtualKeys.Space);
        Assert.Contains(evening, k.Host.View!.Candidates);
    }

    [Fact]
    public static void Today_IsOfferedOnlyForTheWholeInput()
    {
        var k = new Keyboard(now: () => Tuesday);
        k.Type("kyou ");
        Assert.Equal("今日", k.Host.View!.Candidates[0], "普通の候補が先");
        Assert.True(k.Host.View.Candidates.Contains("2026年11月10日"), string.Join(",", k.Host.View.Candidates));
        var sentence = new Keyboard(now: () => Tuesday);
        sentence.Type("kyouha ");
        Assert.True(!sentence.Host.View!.Candidates.Contains("2026年11月10日"), "文の一部の きょう には日付を出さない: " + string.Join(",", sentence.Host.View.Candidates));
    }

    [Fact]
    public static void UtilityClause_JoinsWhatTheEngineSplit()
    {
        var converter = new SplitConverter(new() { ["じこうのあいさつ"] = [new("じこうの", "時候の"), new("あいさつ", "挨拶")] });
        var k = new Keyboard(converter: converter, now: () => Tuesday);
        k.Type("jikounoaisatu ");
        Assert.Equal("時候の挨拶", string.Join("|", k.Host.View!.Clauses!), "1 つの文節にまとめる");
        Assert.Equal("時候の挨拶", k.Host.View.Candidates[0], "普通の候補が先");
        Assert.True(k.Host.View.Candidates.Contains("晩秋の候"), string.Join(",", k.Host.View.Candidates));
    }

    [Fact]
    public static void ChoiceInAJoinedClause_IsUsedNextTime()
    {
        // 変換エンジンが分けた文節 (じこうの|あいさつ) を 1 つにまとめても、選び直した普通の候補は次の変換で先頭になる (#1716 のレビュー)
        var converter = new SplitConverter(new() { ["じこうのあいさつ"] = [new("じこうの", "時候の"), new("あいさつ", "挨拶")] });
        var history = new ConversionHistory(null);
        IReadOnlyList<string> More(string reading) => reading == "じこうのあいさつ" ? ["時候のあいさつ"] : [];
        Choose(new Keyboard(converter: converter, history: history, moreCandidates: More, now: () => Tuesday), "jikounoaisatu", "時候のあいさつ");
        Assert.Equal("時候のあいさつ", history.Get("じこうのあいさつ"), "普通の候補は覚える");
        var next = new Keyboard(converter: converter, history: history, moreCandidates: More, now: () => Tuesday);
        next.Type("jikounoaisatu ");
        Assert.Equal("時候のあいさつ", next.Host.View!.Candidates[next.Host.View.SelectedIndex], string.Join(",", next.Host.View.Candidates));
        Assert.True(next.Host.View.Candidates.Contains("晩秋の候"), "ユーティリティの候補も出る");
    }

    [Fact]
    public static void UtilityCandidates_AreNotLearned()
    {
        var history = new ConversionHistory(null);
        var phrases = new PhraseHistory(null);
        var k = new Keyboard(history: history, predictor: new Predictor(phrases, null, history), now: () => Tuesday);
        Choose(k, "jikou", "晩秋の候");
        Assert.Equal("晩秋の候", k.Host.Document);
        Assert.True(history.Get("じこう") is null, "時候の挨拶を覚えない");
        Assert.True(!phrases.StartingWith("じこう").Any(), "予測変換にも覚えない");
        Choose(k, "3syaku", "約90.91cm");
        Assert.True(history.Get("3しゃく") is null, "尺貫法を覚えない");
    }

    [Fact]
    public static void EngineDateAndVersion_AreNotLearned()
    {
        // 変換エンジン (Mozc) が今日の日時・版から作る候補 (あした → 2026/11/11、ことし → 令和八年) も覚えない
        var history = new ConversionHistory(null);
        var phrases = new PhraseHistory(null);
        IReadOnlyList<string> More(string reading) => reading switch
        {
            "あした" => ["明日", "2026/11/11", "水曜日"],
            "ことし" => ["今年", "令和八年"],
            "ばーじょん" => ["バージョン", "Mozc-2.31.5851.102"],
            _ => [],
        };
        foreach (var (typed, reading, text) in new[] { ("asita", "あした", "2026/11/11"), ("asita", "あした", "水曜日"), ("kotosi", "ことし", "令和八年"), ("ba-jonn", "ばーじょん", "Mozc-2.31.5851.102") })
        {
            var k = new Keyboard(history: history, predictor: new Predictor(phrases, null, history), moreCandidates: More, now: () => Tuesday);
            Choose(k, typed, text);
            Assert.True(history.Get(reading) is null, $"{reading} → {text} を覚えない");
        }
        Assert.True(!phrases.StartingWith("ことし").Any(), "予測変換にも覚えない");
        var ordinary = new Keyboard(history: history, moreCandidates: More, now: () => Tuesday);
        Choose(ordinary, "asita", "明日");
        Assert.Equal("明日", history.Get("あした"), "普通の語は覚える");
        var weekday = new Keyboard(history: history, moreCandidates: reading => reading == "かようび" ? ["火曜日"] : [], now: () => Tuesday);
        Choose(weekday, "kayoubi", "火曜日");
        Assert.Equal("火曜日", history.Get("かようび"), "読みに ようび がある 火曜日 は覚える");
    }


    [Fact]
    public static void KanjiNumbers_AreOfferedForDigitsOnly()
    {
        // 変換エンジンによっては打った数字を漢数字にしないので、Meltype が出す (issue #344)
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history);
        k.Type("2026 ");
        var candidates = k.Host.View!.Candidates;
        Assert.True(candidates.Contains("二〇二六") && candidates.Contains("二千二十六") && candidates.Contains("弐千弐拾六"), string.Join(",", candidates));
        Choose(new Keyboard(history: history), "12345", "一万二千三百四十五");
        Assert.Equal("一万二千三百四十五", history.Get("12345"), "選んだ漢数字は覚える (issue #672)");
        Assert.Equal("〇〇一|(001)|（001）", string.Join("|", KanjiNumberConversion.Candidates("001")), "先頭が 0 の数字は位取りしない");
        var numbered = new Keyboard();
        numbered.Type("1 ");
        Assert.True(numbered.Host.View!.Candidates.Contains("(1)") && numbered.Host.View!.Candidates.Contains("（1）"), "箇条書きの番号 (issue #2256)");
        Assert.Equal(0, KanjiNumberConversion.Candidates("12a").Count, "数字だけでなければ出さない");
        var sentence = new Keyboard();
        sentence.Type("2026nen ");
        Assert.True(!sentence.Host.View!.Candidates.Contains("二〇二六"), "文の途中の数字には出さない");
    }

    [Fact]
    public static void StaleLearning_IsDroppedWhenLoaded()
    {
        // 前の版が覚えてしまった日時・版・時候の挨拶・クリップボードの文字は、読み込むときに捨てる。普通の語は残す
        using var directory = new TempDirectory();
        string[][] entries =
        [
            ["あした", "2026/11/11"], ["きのう", "月曜日"], ["ことし", "令和八年"], ["ばーじょん", "Meltype-1.4.1"],
            ["じこう", "晩秋の候"], ["くりっぷぼーど", "パスワード123"], ["ほかの", "！\uFFFC他のメッセージオプション"],
            ["きょう", "京"], ["かようび", "火曜日"], ["じこう", "時効"], ["れいわ8ねん", "2026年"], ["くりっぷぼーど", "クリップボード"],
        ];
        var conversions = directory.Write("conversions.json", "{" + string.Join(",", entries.Take(9).Select(e => $"\"{e[0]}\":{{\"Text\":\"{e[1]}\",\"Used\":\"2026-11-01T00:00:00Z\"}}")) + "}");
        var history = new ConversionHistory(conversions);
        foreach (var reading in new[] { "あした", "きのう", "ことし", "ばーじょん", "ほかの" }) Assert.True(history.Get(reading) is null, $"{reading} は捨てる");
        Assert.Equal("京", history.Get("きょう"));
        Assert.Equal("火曜日", history.Get("かようび"), "読みに ようび がある語は残す");
        foreach (var (reading, text, kept) in new[] { ("じこう", "晩秋の候", false), ("くりっぷぼーど", "パスワード123", false), ("じこう", "時効", true), ("れいわ8ねん", "2026年", true), ("くりっぷぼーど", "クリップボード", true) })
            Assert.Equal(!kept, StaleWords.IsStale(reading, text), $"{reading} → {text}");
        var phrases = directory.File("phrases.txt");
        File.WriteAllLines(phrases, ["きょうは\t2026/11/10は\t3\t0", "きょうは\t今日は\t3\t0", "きょうの\t今日の！\uFFFC他のメッセージオプション\t3\t0"]);
        Assert.Equal("今日は", string.Join(",", new PhraseHistory(phrases).StartingWith("きょ")), "予測変換の語句も捨てる");
    }

    [Fact]
    public static void ScreenTextInACandidate_IsNotLearned()
    {
        // 画面の文字 (U+FFFC を含む) が混ざった候補は、選んでも覚えない (issue #1537)
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history, moreCandidates: reading => reading == "ほかの" ? ["他の", "！\uFFFC他のメッセージオプション"] : []);
        Choose(k, "hokano", "！\uFFFC他のメッセージオプション");
        Assert.True(history.Get("ほかの") is null, "変換履歴に覚えない");
        var ordinary = new Keyboard(history: history, moreCandidates: reading => reading == "ほかの" ? ["他の", "外の"] : []);
        Choose(ordinary, "hokano", "外の");
        Assert.Equal("外の", history.Get("ほかの"), "普通の語は覚える");
    }

    [Fact]
    public static void Issue345_KanjiFromRadicalNames()
    {
        // #345: 部首の呼び名を「に」でつなぐと、それらを含む漢字を、説明どおりの字から最初の候補に出す。
        // 後ろに変換エンジンの候補 (言偏にふるとり。字の書き方を説明するときに打つ) も残す
        var converter = new SplitConverter(new() { ["ごんべんにふるとり"] = [new("ごんべんに", "言偏に"), new("ふるとり", "ふるとり")] });
        var k = new Keyboard(converter: converter, now: () => Tuesday);
        k.Type("gonbennnifurutori ");
        var shown = k.Host.View!.Candidates.ToList();
        Assert.Equal("誰", k.Host.View!.Candidates[k.Host.View.SelectedIndex], string.Join(",", shown));
        Assert.Equal("誰", shown[0], string.Join(",", shown));
        Assert.True(shown.Contains("言偏にふるとり") && shown.Contains("ごんべんにふるとり"), "変換エンジンの候補とかなも残す: " + string.Join(",", shown));

        // 候補の一覧を広げても、変換エンジンの候補は漢字の後ろに入る (漢字の間に入らない)
        IReadOnlyList<string> More(string reading) => reading == "ごんべんにふるとり" ? ["言偏にふるとり", "ごんべんにふるとり"] : [];
        var expanded = new Keyboard(converter: converter, moreCandidates: More, now: () => Tuesday);
        expanded.Type("gonbennnifurutori ");
        var all = expanded.Host.View!.Candidates.ToList();
        Assert.True(all.IndexOf("言偏にふるとり") > all.IndexOf("讎"), string.Join(",", all));

        // 説明どおりの字 (余分な要素の無い字) が先。ほかの要素も含む字 (護・体・深) はその後ろ
        Assert.Equal("誰", Kanji("ごんべんにふるとり")[0], string.Join(",", Kanji("ごんべんにふるとり")));
        Assert.Equal("休", Kanji("にんべんにき")[0], string.Join(",", Kanji("にんべんにき")));
        Assert.Equal("沐", Kanji("さんずいにき")[0], string.Join(",", Kanji("さんずいにき")));
        // 呼び名の揺れ (ことばへん)。呼び名の中の「に」(にんべん) は区切りでない
        Assert.Equal("誰", Kanji("ことばへんにふるとり")[0]);
    }

    [Fact]
    public static void HarderVariant_ByPhrase()
    {
        // 「難しい方の斎藤」のように呼ぶ旧字体・異体字を、むずかしいほうの + 読み で出す (candidates.txt)。
        // 変換エンジンが 難しい方の|斎藤 と文節に分けても、読み全体が補助辞書の語なので 1 つの文節にまとめ、2 番目の候補に出す
        var converter = new SplitConverter(new() { ["むずかしいほうのさいとう"] = [new("むずかしいほうの", "難しい方の"), new("さいとう", "斎藤")] });
        var k = new Keyboard(converter: converter);
        k.Type("muzukasiihounosaitou ");
        var shown = k.Host.View!.Candidates.ToList();
        Assert.True(shown.Count > 1 && shown[0] == "難しい方の斎藤" && shown[1] == "齋藤", string.Join(",", shown));
        k = new Keyboard(converter: converter);
        Choose(k, "muzukasiihounosaitou", "齊藤");
        Assert.Equal("齊藤", k.Host.Document);
    }

    [Fact]
    public static void Issue345_EverydayWordsAreNotRadicalNames()
    {
        // 逆向き: 呼び名 1 つだけ・「と」でつないだもの・呼び名でない語は出さない
        Assert.True(Kanji("ごんべん").Count == 0, "1 つだけ");
        Assert.True(Kanji("ごんべんとふるとり").Count == 0, "と ではつながない");
        // 「名詞 に 動詞」の句 (きにかける = 気にかける)。先頭は部首にしか使わない名前だけにする
        foreach (var phrase in new[] { "ひとくち", "ひとつき", "ひととき", "ひとめ", "かねとひと", "いしとき", "にほんにいく", "きのうにいった",
            "きにかける", "ひにかける", "めにみる", "てにいれる", "みみにいれる", "こころにきめる", "かいにいく", "やまにのぼる", "かわにいく", "いしにかく" })
            Assert.True(Kanji(phrase).Count == 0, phrase);
        // よく使う語 (readings.txt) とカタカナ語は、どれも呼び名の並びにならない。なれば、普通の変換が漢字の候補に置き換わる
        foreach (var name in new[] { "readings.txt", "readings-extra.txt", "katakana.txt" })
        {
            var words = Libraries.Lexicon.DictionarySource.DataLines(Libraries.Lexicon.DictionarySource.ReadEmbedded(name)).Select(l => l.Split('\t')[0]);
            Assert.Equal("", string.Join(",", words.Where(w => Kanji(w).Count > 0).Take(10)), name);
        }
    }

    private static List<string> Kanji(string reading) => KanjiPartsConversion.Find(reading);

    [Fact]
    public static void ColorConversion_ConvertsHexRgbAndHsl()
    {
        Assert.Equal("#dadada|#DADADA|rgb(218, 218, 218)|hsl(0, 0%, 85%)", string.Join("|", FunctionCandidates("hex(dadada)")));
        Assert.Equal("#dadada|#DADADA|rgb(218, 218, 218)|hsl(0, 0%, 85%)", string.Join("|", FunctionCandidates("HEX(dadada)")));
        Assert.Equal("#000000|rgb(0, 0, 0)|hsl(0, 0%, 0%)", string.Join("|", FunctionCandidates("hex(000000)")));
        Assert.Equal("#f00|#ff0000|#FF0000|rgb(255, 0, 0)|hsl(0, 100%, 50%)", string.Join("|", FunctionCandidates("hex(f00)")));
        Assert.Equal("#f008|#ff000088|#FF000088|rgba(255, 0, 0, 0.533)|hsla(0, 100%, 50%, 0.533)", string.Join("|", FunctionCandidates("hex(f008)")));
        Assert.Equal("#3b82f6|#3B82F6|rgb(59, 130, 246)|hsl(217, 91%, 60%)", string.Join("|", FunctionCandidates("rgb(59,130,246)")));
        Assert.Equal("#3c83f6|#3C83F6|rgb(60, 131, 246)|hsl(217, 91%, 60%)", string.Join("|", FunctionCandidates("hsl(217,91%,60%)")));
        Assert.Equal("#ff000080|#FF000080|rgba(255, 0, 0, 0.5)|hsla(0, 100%, 50%, 0.5)", string.Join("|", FunctionCandidates("rgba(255,0,0,0.5)")));

        // 逆向きの例: 裸の #・未登録の関数名・不正な引数は色変換しない
        foreach (var nonColor in new[] { "#cafe", "#2422", "#dadada", "#3b82f6", "#123456", "myhex(dadada)", "rgb(akamidoriao)", "rgb(256,0,0)", "hex(12345)" })
            Assert.Equal("", string.Join("|", FunctionCandidates(nonColor)), $"{nonColor} は色変換しない");

        // hex(dadada) で Space 1 回押すと #dadada が第一候補になり確定できる
        var spaceHex = new Keyboard();
        spaceHex.Type("hex(dadada) ");
        Assert.Equal("#dadada", spaceHex.Host.View!.Candidates[0], "Space 1 回で #dadada が第一候補");
        Assert.Equal("#dadadaff|#dadadaff|#dadadaff|#d9d9d9ff|", string.Join("|", spaceHex.Host.View.Colors!));
        spaceHex.Press(VirtualKeys.Return);
        Assert.Equal("#dadada", spaceHex.Host.Document);

        // 予測候補 ON でも、Tab は予測を出さずに変換を始める
        var tabHex = new Keyboard(tabConversion: true);
        tabHex.Settings.PredictiveCandidates = true;
        tabHex.Type("hex(dadada)");
        tabHex.Press(VirtualKeys.Tab);
        Assert.Equal("#dadada", tabHex.Host.View?.Candidates[0], "Tab で #dadada が第一候補");

        // rgb(59,130,246)・HEX(dadada) も Space 1 回で変換候補が開き、括弧内の途中 Space は色変換にしない
        var spaceRgb = new Keyboard();
        spaceRgb.Type("rgb(59,130,246) ");
        Assert.Equal("#3b82f6", spaceRgb.Host.View!.Candidates[0]);
        var upperHex = new Keyboard();
        upperHex.Type("HEX(dadada) ");
        Assert.Equal("#dadada", upperHex.Host.View!.Candidates[0]);
        var midSpace = new Keyboard();
        midSpace.Type("rgb(59, ");
        Assert.True(midSpace.Host.View?.Colors is null, "括弧内の途中 Space では色変換にしない");

        // #2422 や #dadada には予測候補も変換候補も色変換を出さず、色見本も付けない
        var issueHistory = new ConversionHistory(null);
        var issuePhrases = new PhraseHistory(null);
        var titles = new GitHubIssueTitles((repo, number) => Task.FromResult<string?>(repo == "yksr-melt/Meltype" && number == 2422 ? "テストIssue" : null));
        var issueKey = new Keyboard(history: issueHistory, predictor: new Predictor(issuePhrases, null, issueHistory)) { GitHubRepository = "yksr-melt/Meltype", GitHubTitles = titles };
        issueKey.Type("#2422");
        Assert.True(issueKey.Host.View!.Predictions is null && issueKey.Host.View.Colors is null, "#2422 の予測候補に色変換を出さない");
        issueKey.Press(VirtualKeys.Convert);
        Assert.Equal("#2422", issueKey.Host.View!.Candidates[0]);
        Assert.True(issueKey.Host.View.Candidates.Contains("#2422 テストIssue"), "GitHub Issue 候補を維持する");
        Assert.True(issueKey.Host.View.Colors is null, "Issue 参照の候補に色見本を付けない");

        var dadada = new Keyboard();
        dadada.Type("#dadada ");
        Assert.True(dadada.Host.View?.Colors is null, "#dadada で色変換を出さない");

        var learnCheck = new Keyboard(history: issueHistory, predictor: new Predictor(issuePhrases, null, issueHistory));
        learnCheck.Type("hex(dadada) ");
        learnCheck.Press(VirtualKeys.Return);
        Assert.Equal("#dadada", learnCheck.Host.Document);
        Assert.True(issueHistory.Get("hex(dadada)") is null && !issuePhrases.StartingWith("hex(").Any(), "カラーコード変換は学習しない");
    }
}
