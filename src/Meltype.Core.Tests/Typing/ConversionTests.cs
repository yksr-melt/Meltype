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

/// <summary>変換 (文脈・文節・学習・ユーザー辞書)。</summary>
public static class ConversionTests
{
    private sealed class ContextConverter : TestConverter
    {
        /// <summary>直近の、文脈付きの依頼の文脈。</summary>
        public string? Before { get; private set; }

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before)
        {
            if (before is not null) Before = before;
            return null;
        }
    }
    [Fact]
    public static void Context_IsTheTextBeforeTheCaretAsIs()
    {
        // 変換エンジンには、キャレットの前の文字をそのまま渡す。どこまで使うかは変換エンジンが決める
        var converter = new ContextConverter();
        var k = new Keyboard(converter: converter);
        k.Host.PrecedingText = "昨日は雨でしたが、\n今日は";
        k.Type("kyou ");
        Assert.Equal("昨日は雨でしたが、\n今日は", converter.Before ?? "(なし)");
    }
    [Fact]
    public static void PrecedingText_PassageCrossesSentences()
    {
        // Zenzai の文脈は、改行を除いて文をまたぐ文章 (最大 100 文字)
        Assert.Equal("昨日は雨でしたが、今日は", EngineContext.Passage("昨日は雨でしたが、\n今日は") ?? "(なし)", "改行を除いて文をまたいで渡す");
        var passage = EngineContext.Passage(string.Concat(Enumerable.Repeat("あ", 150)) + "終");
        Assert.Equal(100, passage?.Length ?? 0, "最大 100 文字");
        Assert.True(passage!.EndsWith('終'), "キャレットに近い方を残す");
        Assert.Equal("Hello, this is a pen.", EngineContext.Passage("Hello, this is a pen. ") ?? "(なし)", "英文もそのまま渡す");
    }
    [Fact]
    public static void ParticleAfterACommittedPath()
    {
        const string path = "/usr/bin/php";
        foreach (var forceAlphanumeric in new[] { false, true })
        {
            var keyboard = new Keyboard();
            keyboard.Type(path);
            if (forceAlphanumeric) keyboard.Press(VirtualKeys.F10);
            keyboard.Type("\nwo");
            Assert.Equal("を", keyboard.Showing, path);
            keyboard.Type("\n");
            Assert.Equal((forceAlphanumeric ? path.ToUpperInvariant() : path) + "を", keyboard.Host.Document, path);
        }
    }
    // 実機で報告: 「やあやあ、私だよ」→「やあやあ、だよ私」、「ところでgoogleって」→「ところでってgoogle」
    [Fact]
    public static void ReportedOrderSwaps()
    {
        foreach (var live in new[] { false, true })
        {
            var k = new Keyboard(live);
            k.Type("tokorodegooglette\n");
            Assert.Equal("ところでgoogleって", string.Concat(k.Host.Output), $"live={live}");

            k = new Keyboard(live);
            k.Type("yaayaa,watashidayo\n");
            Assert.Equal("やあやあ、わたしだよ", string.Concat(k.Host.Output), $"live={live}");
        }
    }
    [Fact]
    public static void Clauses_SokuonAfterKatakanaIsKatakana()
    {
        // 報告: すぱいだーまっ → スパイダーマっ。カタカナの語の後ろの「っ」の文節はカタカナの「ッ」にする。
        var k = new Keyboard();
        k.Type("supaida-maxtu ");
        Assert.Equal("スパイダーマ|ッ", string.Join("|", k.Host.View!.Clauses!));
    }
    [Fact]
    public static void Clauses_InterjectionE_AndGachi()
    {
        // summary.json: 文頭の「え、」が 得、、がちで が 勝ちで になっていた (勝ち の読みは かち)
        // 英日の区切りの別案 (え、し|ran) があると文全体の 1 文節になるので、文節の区切りでなく変換した文で比べる
        foreach (var (typed, expected) in new[] { ("e,shiran ", "え、知らん"), ("ekaku ", "絵描く"), ("gachideyabai ", "ガチでヤバい"),
            // 英単語 + 付属語・する: python|奈良、push|下、commit|死体 になっていた。英単語の無いところ (なら = 奈良、した = 下) は変換エンジンのまま
            ("pythonnara ", "pythonなら"), ("nara ", "奈良"), ("pushshita ", "pushした"), ("commitshitai ", "commitしたい"), ("shita ", "下") })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, string.Concat(k.Host.View!.Clauses!), typed);
        }
    }
    [Fact]
    public static void CorpusContextRules_PreferChatFormsWhenCued()
    {
        var rules = ContextRules.Load(null);
        Assert.Equal("ガチで", ChooseKana(rules, "かちで", "終わってる")!);
        Assert.Equal("垢", ChooseKana(rules, "あか", "Twitterのアカウント")!);
        Assert.Equal("鯖", ChooseKana(rules, "さば", "Discordコミュ")!);
        Assert.Equal("めるちゃん", ChooseKana(rules, "めるちゃん", "先輩")!);
        Assert.Equal("ガチで", ChooseKana(rules, "かちで", "オンゲーしかしてないから知らん")!);
        Assert.Equal("音ゲーしか", ChooseKana(rules, "おんげーしか", "ACの曲を漁ろう")!);
        Assert.Equal("淫夢", ChooseKana(rules, "いんゆめ", "R18画像")!);
        Assert.Equal("すこん部", ChooseKana(rules, "すこんぶ", "鯖のオーナー")!);
        Assert.Equal("音ゲーしか", ChooseKana(rules, "おんげーしか", "してないから")!);
        Assert.Equal("淫", ChooseKana(rules, "いん", "夢のr－18画像")!);
        Assert.Equal("鯖", ChooseKana(rules, "さば", "すこん部のオーナ人")!);
        Assert.Equal("え", ChooseKana(rules, "え", "ほんと")!);
        Assert.Equal("うちの", ChooseKana(rules, "うちの", "家族は")!);
        Assert.Equal("ねむ", ChooseKana(rules, "ねむ", "先輩に聞いて")!);
        Assert.Equal("いま", ChooseKana(rules, "いま", "やるなら")!);
        Assert.Equal("垢", ChooseKana(rules, "あか", "ログインできなくなって")!);
        Assert.Equal("なに", ChooseKana(rules, "なに", "って")!);
        Assert.Equal("めるちゃん", ChooseKana(rules, "めるちゃん", "後輩")!);
    }
    [Fact]
    public static void QuestionParticle_KaStaysKana()
    {
        // Mozc だけで変換したとき、名詞の後ろの疑問の か を 化 にしない (ワークアラウンド: Mozc の誤変換)
        foreach (var (typed, expected) in new[] { ("hiruka ", "昼|か"), ("inuka ", "犬|か") })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, string.Join("|", k.Host.View!.Clauses!), typed);
        }
    }
    [Fact]
    public static void Context_FromTextBeforeCaret()
    {
        // 直前に確定済みの文字 (入力欄から読む) が英語なら英語、日本語なら日本語。
        var k = new Keyboard();
        k.Host.PrecedingText = "I love ";
        k.Type("sushi");
        Assert.Equal("sushi", k.Showing);

        k = new Keyboard();
        k.Host.PrecedingText = "今日は";
        k.Type("sushi");
        Assert.Equal("すし", k.Showing);

        k = new Keyboard();
        k.Host.PrecedingText = "hello ";
        k.Type(",");
        Assert.Equal(",", k.Showing, "英文の続き (空白で終わる英語の後ろ) のカンマは半角");

        k = new Keyboard();
        k.Host.PrecedingText = "今日は";
        k.Type(",");
        Assert.Equal("、", k.Showing, "日本語の続きなら読点");
    }
    [Fact]
    public static void UserDictionary_EnglishReadingConvertsToTheRegisteredWord()
    {
        // #764: 英字の読み (atm) に英単語 (Atmosphere) を登録したら、その読みだけを打って変換したときに出す
        var dictionary = new UserDictionary(null);
        dictionary.Add("atm", "Atmosphere");
        var k = new Keyboard(userDictionary: dictionary);
        k.Type("atm \n");
        Assert.Equal("Atmosphere", k.Host.Document);
        var sentence = new Keyboard(userDictionary: dictionary);
        sentence.Type("atmdeharau\n");
        Assert.True(!sentence.Host.Document.Contains("Atmosphere"), "文の中の atm は登録語にしない: " + sentence.Host.Document);
    }
    [Fact]
    public static void Conversion_UsesTextBeforeCaretAsContext()
    {
        var k = new Keyboard();
        k.Host.PrecedingText = "この本は";
        k.Type("atsui ");
        Assert.Equal("この本は", k.Converter.LastContext, "キャレットの前の日本語を変換エンジンに文脈として渡す");
    }
    [Fact]
    public static void Conversion_ContextRulesIke()
    {
        var rules = ContextRules.Load(null);
        Assert.Equal("行け", ChooseKana(rules, "いけ", "ねむ学校"), "学校いけ → 行け (池にしない)");
        Assert.Equal("行けよ", ChooseKana(rules, "いけよ", "早く"), "助詞付きでも 行け");
        Assert.Equal("池", ChooseKana(rules, "いけ", "公園の"), "公園なら 池");
        Assert.Equal(null, ChooseKana(rules, "いけん", "学校の"), "意見 を 行けん にしない");
        Assert.Equal(null, ChooseKana(rules, "いけない", "学校で"), "いけない を 行けない にしない");
    }
    /// <summary>先頭部分だけを変換した結果 (変換エンジンの代わり)。</summary>
    private static string? ConvertStem(string head) => head switch
    {
        "かく" => "書く",
        "かわ" => "川",
        "かち" => "勝ち",
        "はし" => "橋",
        _ => null,
    };
    [Fact]
    public static void Conversion_ContextRulesDoNotReplacePartOfAnotherWord()
    {
        var rules = ContextRules.Load(null);
        foreach (var surrounding in new[] { "メール", "コード", "メール。" })
        {
            foreach (var (reading, engine) in new[]
            {
                ("かくにん", "確認"), ("かくてい", "確定"), ("かくにんを", "確認を"), ("かくにんしたら", "確認したら"),
                ("かくていして", "確定して"), ("かくとう", "格闘"), ("かくりつ", "確率"),
            })
                Assert.Equal(null, rules.Choose(reading, surrounding, engine, ConvertStem), $"{surrounding}: {reading} ({engine}) の途中を 書く にしない");
        }
        foreach (var (reading, surrounding, engine) in new[] { ("はしる", "ご飯", "走る"), ("かわいい", "財布", "可愛い"), ("かみなり", "神社", "雷"), ("いしき", "病院", "意識") })
            Assert.Equal(null, rules.Choose(reading, surrounding, engine, ConvertStem), $"{surrounding}: {reading} も語の途中で補正しない");
    }
    [Fact]
    public static void Conversion_ContextRulesDoNotReplaceVerbStems()
    {
        // 送り仮名が助詞の頭の文字 (し・さ・っ・す・せ) で始まる動詞も、語の途中で置き換えない (#1352 のレビュー)。
        // 変換エンジンの 隠 / 変わ / 交わ は、かく / かわ の変換ではない。
        var rules = ContextRules.Load(null);
        foreach (var (reading, surrounding, engine) in new[]
        {
            ("かくして", "メール", "隠して"), ("かくした", "メール", "隠した"), ("かくさない", "メール", "隠さない"),
            ("かわった", "泳ぐ", "変わった"), ("かわす", "泳ぐ", "交わす"), ("かわせる", "泳ぐ", "交わせる"),
        })
            Assert.Equal(null, rules.Choose(reading, surrounding, engine, ConvertStem), $"{surrounding}: {reading} ({engine}) の途中を置き換えない");
    }
    [Fact]
    public static void Conversion_ContextRulesKeepOpenEndedParticles()
    {
        // 語尾は列挙しない。変換エンジンが 先頭部分の語 + 残りのかな と区切っていれば補正する (#1352 のレビュー)。
        var rules = ContextRules.Load(null);
        foreach (var (reading, surrounding, engine, expected) in new[]
        {
            ("はしには", "ご飯", "橋には", "箸には"), ("かわでは", "泳ぐ", "皮では", "川では"),
            ("あついので", "気温", "厚いので", "暑いので"), ("あついけど", "気温", "厚いけど", "暑いけど"), ("あついよね", "気温", "厚いよね", "暑いよね"),
            ("かくけど", "メール", "描くけど", "書くけど"), ("しようでした", "API", "使用でした", "仕様でした"),
            ("せんたくしてる", "服", "選択してる", "洗濯してる"), ("しょうめいされる", "部屋", "証明される", "照明される"),
            // 規則に無い語でも、先頭部分だけを変換した結果なら同じ区切り (勝ち|で)
            ("かちで", "終わってる", "勝ちで", "ガチで"),
        })
            Assert.Equal(expected, rules.Choose(reading, surrounding, engine, ConvertStem), $"{surrounding}: {reading} ({engine}) を補正する");
    }
    [Fact]
    public static void Conversion_ContextRulesKeepParticlesAndInflections()
    {
        var rules = ContextRules.Load(null);
        foreach (var (reading, surrounding, engine, expected) in new[]
        {
            ("かく", "メール", "核", "書く"), ("かく", "イラスト", "書く", "描く"), ("かくよ", "メール", "描くよ", "書くよ"),
            ("はしを", "ご飯", "橋を", "箸を"), ("かわから", "泳ぐ", "皮から", "川から"), ("おんげーしか", "ACの曲", "おんげーしか", "音ゲーしか"),
            ("かいとうして", "質問", "解答して", "回答して"), ("しようです", "API", "使用です", "仕様です"),
        })
            Assert.Equal(expected, rules.Choose(reading, surrounding, engine, ConvertStem), $"{surrounding}: {reading} ({engine}) の補正は残す");
        Assert.Equal(null, ChooseKana(rules, "いけないよ", "学校で"), "長い規則に手がかりがなくても、短い いけ に戻らない");
        rules.AddText("かくにん 確認 : メール");
        Assert.Equal("確認を", rules.Choose("かくにんを", "メール", "確認を", ConvertStem), "ユーザーの長い規則を優先する");
        Assert.Equal(null, rules.Choose("かくにんを", "コード", "確認を", ConvertStem), "長い規則に手がかりがなければ変換エンジンに任せる");
    }
    [Fact]
    public static void Conversion_ContextRulesPreserveKakuninAndKakutei()
    {
        // #348 のコメント: メール・コードの文脈でも「確認」「確定」を変換エンジンの結果から壊さない。
        foreach (var live in new[] { false, true })
        {
            foreach (var context in new[] { "メールを", "コードで" })
            {
                foreach (var (typed, expected) in new[]
                {
                    ("kakuninn", "確認"), ("kakutei", "確定"),
                    ("kakuninshitara", "確認したら"), ("kakuteishite", "確定して"),
                })
                {
                    var k = new Keyboard(live: live);
                    k.Host.PrecedingText = context;
                    k.Type(typed + " \n");
                    Assert.Equal(expected, k.Host.Document, $"live={live}, {context}: {typed}");
                }
            }
        }
    }
    [Fact]
    public static void Conversion_ContextRulesPickTheRightWord()
    {
        var k = new Keyboard();
        k.Host.PrecedingText = "今日の気温は";
        k.Type("atsui ");
        Assert.Equal("暑い", k.Host.View!.Clauses![0], "気温 が前にあれば あつい → 暑い");

        k = new Keyboard();
        k.Host.PrecedingText = "財布の";
        k.Type("kawa ");
        Assert.Equal("革", k.Host.View!.Clauses![0], "財布 が前にあれば かわ → 革");

        k = new Keyboard();
        k.Type("kawa ");
        Assert.Equal("川", k.Host.View!.Clauses![0], "手がかりが無ければ変換エンジンの結果");
    }
    [Fact]
    public static void Conversion_LearnsUserChoice()
    {
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history);
        k.Type("toutennwo ");
        var candidates = k.Host.View!.Candidates;
        var index = candidates.ToList().IndexOf("、を");
        Assert.True(index > 0, string.Join(",", candidates));
        for (var i = 0; i < index; i++) k.Type(" ");
        k.Type("\n");
        Assert.Equal("、を", k.Host.Output.Single());

        k = new Keyboard(history: history);
        k.Type("toutennwo ");
        Assert.Equal("、を", k.Host.View!.Clauses![0], "前に選び直した変換が最初の候補になる");
    }
    [Fact]
    public static void LearningOff_RemembersNothing()
    {
        // #277: 設定 Settings.LearningEnabled が OFF なら、選び直した変換も、F10 で英字に直した語も覚えない
        var history = new ConversionHistory(null);
        var languages = new LanguageMemory(null);
        var k = new Keyboard(history: history, languages: languages) { Learning = false };
        k.Type("toutennwo ");
        var index = k.Host.View!.Candidates.ToList().IndexOf("、を");
        for (var i = 0; i < index; i++) k.Type(" ");
        k.Type("\n");
        Assert.Equal("、を", k.Host.Output.Single());
        k.Type("api");
        k.Press(VirtualKeys.F10);
        k.Type("\n");
        Assert.Equal(0, history.Count, "変換を覚えない");
        Assert.Equal(0, languages.Entries().Count, "英字に直した語を覚えない");
    }
    [Fact]
    public static void LearningOff_DoesNotUseLearnedData()
    {
        // 設定 Settings.LearningEnabled が OFF なら、今まで覚えた分も使わない。消しはしないので、ON に戻すとまた使う
        var history = new ConversionHistory(null);
        history.Remember("はしを", "箸を");
        var languages = new LanguageMemory(null);
        languages.Remember("tao", english: true, explicitChoice: true);
        languages.Remember("google", english: false, explicitChoice: true);
        var phrases = new PhraseHistory(null);
        phrases.Remember("にほんごでにゅうりょく", "日本語で入力");
        var dictionary = TranslationDictionary.Parse("川\tn\triver,stream");
        var translations = new ChoiceCounts(null, "英訳の学習データ");
        translations.Remember("かわ", "stream");
        var predictor = new Predictor(phrases, () => [("にほんごかいわ", "日本語会話")], history);
        Keyboard Create(bool learning) => new(history: history, languages: languages, predictor: predictor, translations: dictionary, translationHistory: translations) { Learning = learning };
        string Typed(bool learning, string keys)
        {
            var k = Create(learning);
            k.Type(keys);
            return k.Showing ?? "";
        }
        List<string> Candidates(bool learning, string keys)
        {
            var k = Create(learning);
            k.Type(keys);
            return k.Host.View!.Candidates.ToList();
        }
        List<string> Predictions(bool learning, string keys)
        {
            var k = Create(learning);
            k.Type(keys);
            return k.Host.View!.Predictions?.ToList() ?? [];
        }
        Assert.Equal("箸を", Candidates(true, "hashiwo ")[0], "ON: 選び直した変換");
        Assert.True(Candidates(false, "hashiwo ")[0] != "箸を", "OFF: 選び直した変換");
        Assert.Equal("tao", Typed(true, "tao"), "ON: 英字に直した語");
        Assert.Equal("たお", Typed(false, "tao"), "OFF: 英字に直した語");
        Assert.True(Typed(true, "google") != "google", "ON: かなに直した語");
        Assert.Equal("google", Typed(false, "google"), "OFF: かなに直した語");
        Assert.True(Predictions(true, "nihongo").Contains("日本語で入力"), "ON: 予測変換の語句");
        Assert.True(!Predictions(false, "nihongo").Contains("日本語で入力"), "OFF: 予測変換の語句");
        Assert.True(Predictions(false, "nihongo").Contains("日本語会話"), "OFF でもユーザー辞書の語は予測する");
        int Place(bool learning) => Candidates(learning, "kawa ").IndexOf("stream");
        Assert.True(Place(true) < Place(false), $"選んだ英訳: ON {Place(true)} / OFF {Place(false)}");
        Assert.Equal("箸を", history.Get("はしを"), "OFF で打っても消えない");
        Assert.Equal(true, languages.Get("tao"), "OFF で打っても消えない");

        // 同じ入力欄で ON に戻したら、次の入力から使う
        var toggled = Create(learning: false);
        toggled.Type("tao\n");
        toggled.Learning = true;
        toggled.Type("tao");
        Assert.Equal("tao", toggled.Showing, "ON に戻すと使う");
    }
    [Fact]
    public static void UserDictionary_ReadingThatStaysAscii_IsUsed()
    {
        // zh → ← のように、ローマ字として読めずに英字のまま残る読みを登録しても、変換で使われていなかった
        var dictionary = new UserDictionary(null, builtIn: false);
        dictionary.Add("zh", "←");
        var k = new Keyboard(userDictionary: dictionary);
        k.Type("zh ");
        Assert.Equal("←", k.Host.View!.Clauses![0]);

        k = new Keyboard(live: true, userDictionary: dictionary);
        k.Type("zh ");
        Assert.Equal("←", k.Host.View!.Clauses![0], "ライブ変換でも使う");
    }
    [Fact]
    public static void UserDictionary_WholeAsciiReading_IsOneClause()
    {
        // 打った英字全体を読みに登録した語は、英字が区間 (hello|world) に分かれても候補に出す
        foreach (var reading in new[] { "helloworld", "githubpython" })
        {
            var dictionary = new UserDictionary(null, builtIn: false);
            dictionary.Add(reading, "登録候補");
            var k = new Keyboard(userDictionary: dictionary);
            k.Type(reading + " ");
            Assert.Equal("登録候補", string.Join("|", k.Host.View!.Clauses!), reading);
        }

        // ローマ字として読める読み (go) は、登録した語の後ろに、その読みの漢字も出す (#1141)
        var go = new UserDictionary(null, builtIn: false);
        go.Add("go", "登録候補");
        foreach (var key in new[] { VirtualKeys.Space, VirtualKeys.Convert })
        {
            var k = new Keyboard(userDictionary: go, moreCandidates: reading => reading == "ご" ? ["後", "語", "碁"] : []);
            k.Type("go");
            k.Press(key);
            var candidates = k.Host.View!.Candidates;
            Assert.Equal("登録候補", candidates[0], $"{key}");
            Assert.True(candidates.Contains("go") && candidates.Contains("碁"), $"{key}: " + string.Join(",", candidates));
        }
    }
    [Fact]
    public static void UserDictionary_AsciiReading_TabConverts()
    {
        // 英語と判定する読み (hello) を登録したら、Tab でも Space と同じく変換する
        var dictionary = new UserDictionary(null, builtIn: false);
        dictionary.Add("hello", "登録候補");
        var k = new Keyboard(userDictionary: dictionary, tabConversion: true);
        k.Type("hello");
        k.Press(VirtualKeys.Tab);
        Assert.Equal("登録候補", k.Host.View!.Clauses![0]);
    }
    [Fact]
    public static void UserDictionary_SavesAndLoads()
    {
        using var directory = new TempDirectory();
        var path = directory.File("userdict.txt");
        var dictionary = new UserDictionary(path);
        dictionary.Add("きごうとう", "記号等");
        dictionary.Add("おーとあいえむいー", "Meltype");
        var loaded = new UserDictionary(path);
        Assert.Equal("記号等", loaded.Lookup("きごうとう").Single());
        Assert.Equal("Meltype", loaded.Lookup("おーとあいえむいー").Single());
    }
    [Fact]
    public static void Learning_SkipsSingleKana()
    {
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history);
        k.Type("ki  \n"); // き を変換して候補を選び直す
        Assert.Equal(0, history.Count, "1 文字の読みは覚えない (き → 記 が きごうとう まで巻き込むため)");
    }

    [Fact]
    public static void Issue2111_KanaChoiceReplacesLearnedWord()
    {
        // では → 出端 を覚えたあと、かなの では を選んで確定したら、次の では は かなを最初の候補にする
        var history = new ConversionHistory(null);
        history.Remember("では", "出端");
        var k = new Keyboard(history: history);
        k.Type("deha ");
        Assert.Equal("出端", k.Showing, "覚えた語が最初の候補");
        for (var i = 0; i < 30 && k.Showing != "では"; i++) k.Press(VirtualKeys.Space);
        Assert.Equal("では", k.Showing, "かなの候補まで進める");
        k.Type("\n");
        var next = new Keyboard(history: history);
        next.Type("deha ");
        Assert.Equal("では", next.Showing, "選んだかなを覚える");
    }

    [Fact]
    public static void Issue491_LearningCanBeSeparatedByContext()
    {
        var memory = new LanguageMemory(null);
        memory.Remember("nw", english: false, explicitChoice: true, context: false);
        memory.Remember("nw", english: true, explicitChoice: true, context: true);
        Assert.Equal(false, memory.Get("nw", context: false), "日本語の後では日本語");
        Assert.Equal(true, memory.Get("nw", context: true), "英語の後では英語");
        // 学習した語の一覧には、印 (@e / @j) を出さず、語そのものと文脈を分けて返す。消すときは印付きの名前
        var listed = memory.Entries().OrderBy(e => e.Context).ToList();
        Assert.True(listed.All(e => e.Word == "nw"), "語に印が付かない: " + string.Join(",", listed.Select(e => e.Word)));
        Assert.True(listed.Select(e => e.Context).SequenceEqual(["日本語の後", "英語の後"]) || listed.Select(e => e.Context).SequenceEqual(["英語の後", "日本語の後"]), "文脈が分かる");
        memory.Remove([listed.First(e => e.Context == "英語の後").EntryKey]);
        Assert.Equal(1, memory.Entries().Count, "文脈ごとに消せる");
        memory.Remember("nw", english: true, explicitChoice: true, context: true);
        Assert.True(memory.Get("nw") is null, "文脈が分からなければ、文脈ごとの学習は使わない");
        var plain = new LanguageMemory(null);
        plain.Remember("nw", english: true, explicitChoice: true);
        Assert.Equal(true, plain.Get("nw", context: false), "OFF (文脈で分けずに覚えたもの) は今までどおり 1 つだけ");
    }

    [Fact]
    public static void Issue672_DigitChoiceIsLearned()
    {
        var k = new Keyboard(history: new ConversionHistory(null));
        k.Type("1 ");
        var candidates = k.Host.View!.Candidates.ToList();
        Assert.True(candidates.Count >= 2, "候補が 2 つ以上: " + string.Join(",", candidates));
        k.Press(VirtualKeys.Space);
        var chosen = k.Host.View!.Candidates[k.Host.View.SelectedIndex];
        k.Press(VirtualKeys.Return);
        k.Type("1 ");
        Assert.Equal(chosen, k.Host.View!.Candidates[k.Host.View.SelectedIndex], "次に同じ数字を変換したら、選んだ候補が先に出る");
    }

    /// <summary>しけんし を 試験し、しけんしたい を 試験したい にする変換エンジン (issue #1276)。</summary>
    private sealed class ShikenshiConverter : TestConverter
    {
        public override string? Convert(string hiragana, string? before) => hiragana switch
        {
            "しけんし" => "試験し",
            "しけんしたい" => "試験したい",
            _ => null,
        };

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) =>
            Convert(hiragana, before) is { } text ? [new(hiragana, text)] : null;
    }

    [Fact]
    public static void Issue1276_EnglishInTheSameCompositionIsAContextCue()
    {
        // #1276: ph|しけんし の しけんし は、同じ変換ボックスの英字 (ph) を手がかりに 試験紙 にする
        foreach (var live in new[] { false, true })
        {
            var k = new Keyboard(live: live, converter: new ShikenshiConverter());
            k.Type("phsikennsi ");
            Assert.Equal("pH試験紙", k.Host.View?.Text, $"Space (ライブ変換 {live})");
        }
        // 手がかりが無ければ、変換エンジンのまま
        var plain = new Keyboard(converter: new ShikenshiConverter());
        plain.Type("sikennsi ");
        Assert.Equal("試験し", plain.Host.View?.Text);
        // ph を含む英単語は手がかりにしない (php・iphone・phone・graph・alpha の ph)
        foreach (var live in new[] { false, true })
        {
            foreach (var (typed, expected) in new[] { ("phpsikennsitai ", "php試験したい"), ("iphonesikennsitai ", "iPhone試験したい"), ("phonesikennsi ", "phone試験し") })
            {
                var k = new Keyboard(live: live, converter: new ShikenshiConverter());
                k.Type(typed);
                Assert.Equal(expected, k.Host.View?.Text, $"{typed}(ライブ変換 {live})");
            }
        }
        var rules = ContextRules.Load(null);
        Assert.Equal(null, ChooseKana(rules, "しけんし", "graphと alphaの"), "確定済みの英単語の中の ph も手がかりにしない");
        Assert.Equal("試験紙", ChooseKana(rules, "しけんし", "pHの"), "英単語の境界にある pH は手がかり");
    }

    [Fact]
    public static void UserDictionary_AllArrowReadingsRoundTrip()
    {
        // Issue #54: zh・zj・zk・zl に矢印を登録する。ユーザー辞書を保存して読み直しても候補に出る。
        using var directory = new TempDirectory();
        var path = directory.File("userdict.txt");
        var pairs = new[] { ("zh", "←"), ("zj", "↓"), ("zk", "↑"), ("zl", "→") };
        // 利用者の辞書と組込辞書から隔離し、保存・再読込みした4件だけで候補を検査する。
        var dictionary = new UserDictionary(path, builtIn: false);
        foreach (var (reading, word) in pairs)
            Assert.True(dictionary.Add(reading, word) is null, "登録: " + reading);
        var restored = new UserDictionary(path, builtIn: false);
        Assert.Equal(4, restored.Count, "組込辞書を含めず4件を再読込する");
        foreach (var (reading, word) in pairs)
            Assert.Equal(word, restored.Lookup(reading).Single(), reading + "の保存内容を読み直す");

        // z系は組込ショートカットでも同じ矢印になる。独自のASCII読みを追加し、
        // 読込みだけでなく辞書候補の利用が壊れた場合も検出する。
        const string controlReading = "qx";
        const string controlWord = "辞書だけの矢印←";
        Assert.True(restored.Add(controlReading, controlWord) is null, "対照用の読みを登録する");
        restored = new UserDictionary(path, builtIn: false);
        Assert.Equal(controlWord, restored.Lookup(controlReading).Single());
        foreach (var live in new[] { false, true })
            foreach (var (reading, word) in pairs.Append((controlReading, controlWord)))
            {
                var k = new TypingHarness.Keyboard(live: live, userDictionary: restored);
                k.Type(reading + " ");
                Assert.Equal(word, k.Host.View!.Clauses![0], reading + "の候補");
                k.Press(VirtualKeys.Return);
                Assert.Equal(word, k.Host.Document, reading + "の確定");
            }
    }

}
