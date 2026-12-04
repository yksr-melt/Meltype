// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Composition.Utility;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Diagnostics;
using Meltype.Dictionary;
using Meltype.Engine;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;
using Meltype.Libraries.Chars;
using Meltype.Notation;
using static Meltype.Tests.TypingHarness;

namespace Meltype.Tests;

/// <summary>報告された打鍵の再現。</summary>
internal static class IssueReproTests
{
    [Test]
    public static void Issue887_ExeStaysEnglish()
    {
        // xe (ぇ) の小書きの綴りで最後まで読めても、拡張子の exe は英字のまま (えぇ になっていた)
        var k = new Keyboard();
        k.Type("exe");
        Assert.Equal("exe", k.Showing, "exe は英字のまま");
    }
    [Test]
    public static void Issue835_DocsSlashStaysEnglish()
    {
        var k = new Keyboard();
        k.Type("docs/");
        Assert.Equal("docs/", k.Showing, "docs/ は英字のまま");
    }
    [Test]
    public static void Issue833_ConvertKeyOnEnglishTenOffersKana()
    {
        // 英字で見えている TEN も、変換キーで てん の候補が出る (HOGE → ほげ と同じ)
        var k = new Keyboard();
        k.Type("TEN");
        k.Press(VirtualKeys.Convert);
        Assert.True(k.Host.View?.Candidates.Contains("てん") == true, "てん が候補に: " + string.Join(",", k.Host.View?.Candidates ?? []));
        Assert.Equal("てん", k.Showing, "日本語を最初に");
    }
    [Test]
    public static void Issue839_EnglishFirstInput()
    {
        // Enter は打った英字のまま、Space は空白 (ls -la)
        var k = new Keyboard { EnglishFirstInput = true };
        k.Type("ls -la");
        Assert.Equal("ls -la", k.Showing, "英字のまま入力中 (空白も)");
        k.Type("\n");
        Assert.Equal("ls -la", k.Host.Document, "Enter は英字のまま確定");

        // sakura を打って変換キー / ↓ で日本語にする
        foreach (var key in new[] { VirtualKeys.Convert, VirtualKeys.Down })
        {
            var j = new Keyboard { EnglishFirstInput = true };
            j.Type("sakura");
            Assert.Equal("sakura", j.Showing, "変換するまで英字");
            j.Press(key);
            Assert.True(j.Host.View?.Converting == true && j.Host.View.Candidates.Contains("さくら"), "さくら が候補に: " + string.Join(",", j.Host.View?.Candidates ?? []));
            Assert.Equal("さくら", j.Showing, "日本語が最初");
            j = new Keyboard { EnglishFirstInput = true };
            j.Type("tanniwotoru");
            j.Press(key);
            Assert.True(j.Host.View?.Converting == true, $"英字から変換: {key}");
            Assert.Equal("単位を|取る", string.Join("|", j.Host.View!.Clauses!), $"文節: {key}");
            Assert.Equal(0, j.Host.View.SelectedClause, $"先頭の文節: {key}");
        }

        // 設定が OFF なら今までどおり (kyou は日本語)
        var off = new Keyboard();
        off.Type("kyou");
        Assert.Equal("きょう", off.Showing, "OFF は自動判定");
    }
    [Test]
    public static void Issue674_ExtendedYoonSpellings()
    {
        foreach (var (typed, expected) in new[] { ("kye", "きぇ"), ("gwi", "ぐぃ"), ("zwa", "ずぁ"), ("fya", "ふゃ"), ("mye", "みぇ"), ("syi", "しぃ"), ("ryi", "りぃ"), ("hwa", "ふぁ"), ("hye", "ひぇ"), ("swe", "すぇ"), ("gwo", "ぐぉ"), ("dwo", "どぉ") })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, typed);
        }
        // これらの綴りを含む英単語は、かなにしない
        foreach (var word in new[] { "trying", "swan", "swine", "highway", "pathway", "hyena", "babying", "studying", "two", "network", "bye", "rye" })
        {
            var e = new Keyboard();
            e.Type(word);
            Assert.Equal(word, e.Showing, word);
        }
    }
    [Test]
    public static void Issue2417_PendingSplitAcrossSegmentsIsNotDoubled()
    {
        // bug|w: 入力途中の子音 gw の g は英語の区間、w は日本語の区間。g を 2 度出さない
        foreach (var typed in new[] { "bugw", "dogw", "logw" })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(typed, k.Showing, typed);
        }
        AssertCommitted(("bugw", "bugw"), ("dogw", "dogw"), ("bugwo", "bugを"), ("bugwa", "bugわ"));
    }
    [Test]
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
    [Test]
    public static void Issue1213_GreetingPredictions_WithoutLearning()
    {
        // #1213: 学習がなくても、よく使うあいさつを予測の候補に出す
        var predictor = new Predictor(null, null, null);
        foreach (var (kana, phrase) in new[] { ("おは", "おはようございます"), ("ありがとう", "ありがとうございます"), ("おつかれ", "お疲れ様です"), ("よろし", "よろしくお願いします"), ("こんにち", "こんにちは") })
            Assert.True(predictor.PredictJapanese(kana).Contains(phrase), kana + ": " + string.Join(",", predictor.PredictJapanese(kana)));
        Assert.Equal(0, predictor.PredictJapanese("お").Count, "1 文字では出さない");
        // ほかの語の打ち始めにも出る読みでは出さない (どうして・もう少し・今回・おつかい・ありがたい・よろこぶ)
        foreach (var kana in new[] { "どう", "もう", "こん", "おつか", "ありが", "よろ" })
            Assert.Equal(0, predictor.PredictJapanese(kana).Count, kana + ": " + string.Join(",", predictor.PredictJapanese(kana)));
        Assert.True(!predictor.PredictJapanese("こんに").Contains("こんばんは"), "こんにちは と こんばんは は見分けがつくまで出さない");
        // よろしく と打ったときも、どうぞよろしくお願いします を出す (読みの途中から)
        Assert.True(predictor.PredictJapanese("よろしく") is { } yoroshiku && yoroshiku.Contains("よろしくお願いします") && yoroshiku.Contains("どうぞよろしくお願いします"),
            string.Join(",", predictor.PredictJapanese("よろしく")));
        Assert.Equal(0, predictor.PredictJapanese("きょうは").Count, "定型句にない読みでは出さない");
        Assert.True(!predictor.PredictJapanese("こんにちは").Contains("こんにちは"), "打ち終えた読みと同じ語句は出さない");

        // 前に確定した語句を、定型句より先に出す
        var phrases = new PhraseHistory(null);
        phrases.Remember("おはよう", "お早う");
        Assert.Equal("お早う", new Predictor(phrases, null, null).PredictJapanese("おは")[0]);

        // Tab で選んで Enter で確定する。選ばなければ、今までどおり打った読みを確定する
        var k = new Keyboard(predictor: predictor);
        k.Type("oha");
        Assert.True(k.Host.View!.Predictions?.Contains("おはようございます") == true, string.Join(",", k.Host.View.Predictions ?? []));
        k.Press(VirtualKeys.Tab);
        Assert.Equal("おはようございます", k.Showing);
        k.Press(VirtualKeys.Return);
        Assert.Equal("おはようございます", k.Host.Document);

        var plain = new Keyboard(predictor: predictor);
        plain.Type("oha");
        plain.Press(VirtualKeys.Return);
        Assert.Equal("おは", plain.Host.Document);

        // Esc で選ぶのをやめる (打った読みは残る)
        var cancel = new Keyboard(predictor: predictor);
        cancel.Type("yorosi");
        cancel.Press(VirtualKeys.Tab);
        cancel.Press(VirtualKeys.Escape);
        Assert.Equal(-1, cancel.Host.View!.SelectedPrediction);
        cancel.Press(VirtualKeys.Return);
        Assert.Equal("よろし", cancel.Host.Document);
    }
    [Test]
    public static void Issue890_EnglishNamePredictions_FromKanaPrefix()
    {
        // #890: 社名・サービス名を読みで打ちかけたら、英字の名前も予測の候補に出す (設定が ON のとき)
        var predictor = new Predictor(null, null, null);
        Assert.True(Predictor.PredictEnglishNames("しゃお").Contains("Xiaomi"), string.Join(",", Predictor.PredictEnglishNames("しゃお")));
        Assert.True(Predictor.PredictEnglishNames("ぎっと") is { } git && git.Contains("GitHub") && git.Contains("GitLab"), string.Join(",", Predictor.PredictEnglishNames("ぎっと")));
        Assert.True(Predictor.PredictEnglishNames("しゃおみ").Contains("Xiaomi"), "読みを打ち終わっても出す");
        Assert.Equal(1, Predictor.PredictEnglishNames("しゃおみ").Count(w => w == "Xiaomi"), "同じ語は 1 つだけ (しゃおみ・しゃおみー)");
        // #1040・#959: めるたいぷ → Meltype (候補と予測の両方)
        Assert.True(Predictor.PredictEnglishNames("めるた").Contains("Meltype"), string.Join(",", Predictor.PredictEnglishNames("めるた")));
        Assert.True(CandidateDictionary.Load(null).Lookup("めるたいぷ").Contains("Meltype"), "めるたいぷ の候補に Meltype");
        Assert.Equal(0, Predictor.PredictEnglishNames("しゃ").Count, "2 文字では出さない");
        Assert.True(Predictor.PredictEnglishNames("あいあ").Count <= Predictor.MaxPredictions, "多すぎない");
        Assert.Equal(0, Predictor.PredictEnglishNames("ゐゐゐ").Count, "無い読みは出さない");

        var on = new Keyboard(predictor: predictor, englishNamePredictions: true);
        on.Type("shao");
        Assert.True(on.Host.View!.Predictions?.Contains("Xiaomi") == true, "ON なら出る: " + string.Join(",", on.Host.View.Predictions ?? []));
        on.Press(VirtualKeys.Tab);
        while (on.Showing != "Xiaomi" && on.Host.View!.SelectedPrediction < (on.Host.View.Predictions?.Count ?? 0) - 1) on.Press(VirtualKeys.Tab);
        on.Press(VirtualKeys.Return);
        Assert.Equal("Xiaomi", on.Host.Document);

        var off = new Keyboard(predictor: predictor);
        off.Type("shao");
        Assert.True(off.Host.View!.Predictions?.Contains("Xiaomi") != true, "OFF (既定) なら出さない");
    }
    [Test]
    public static void Issue890_EnglishNamePredictions_OffByDefault() =>
        Assert.True(!new Meltype.Config.Settings().EnglishNamePredictions, "既定で OFF");
    [Test]
    public static void Issue545_ExclamationOffersBangBangEmoji()
    {
        var k = new Keyboard();
        k.Type("! ");
        Assert.True(k.Host.View!.Candidates.Contains("‼️"), string.Join(" ", k.Host.View.Candidates));
    }
    [Test]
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
    [Test]
    public static void Issue231_ImeOffersIme()
    {
        // #231: いめ を変換すると IME が候補に出る。後ろの助詞はかなのまま。
        foreach (var (keys, expected) in new[] { ("ime ", "IME"), ("imede ", "IMEで") })
        {
            var k = new Keyboard();
            k.Type(keys);
            var candidates = k.Host.View!.Candidates;
            Assert.True(candidates.Contains(expected), keys + ": " + string.Join(" ", candidates));
        }
    }
    [Test]
    public static void Issue2219_DirectModeConvertsFromTheFirstKey()
    {
        foreach (var (keys, expected) in new[]
        {
            ("temotonopurojekuto", "てもとのぷろじぇくと"),
            ("makuro-rinn", "まくろーりん"),
            ("memorigatarinai", "めもりがたりない"),
        })
        {
            var k = new Keyboard(direct: true, directAutoDetect: true);
            k.Type(keys);
            Assert.True(!k.Direct, $"{keys}: 日本語に切り替わる");
            Assert.Equal("", k.Host.Document, $"{keys}: 先に送った英字が入力欄に残らない");
            k.Type(" \n");
            Assert.Equal(expected, k.Host.Document, keys);
        }

        // 最初に報告された綴りでも、末尾とは独立に「てもと」まで変換欄に入る。
        var reported = new Keyboard(direct: true, directAutoDetect: true);
        reported.Type("temotonopuroject");
        Assert.Equal("", reported.Host.Document);
        Assert.True(reported.Showing?.StartsWith("てもと", StringComparison.Ordinal) == true, reported.Showing ?? "");
    }
    [Test]
    public static void Issue2219_DirectModeKeepsEnglishWordsWhileTyping()
    {
        foreach (var word in new[]
        {
            "template", "memorial", "memories", "matches", "baggage", "bachelor", "authority", "bedding", "biggest", "bending",
            "home-made", "data-driven", "use-case", "meta-analysis", "name-based", "time-zone",
            "bare-bones", "bare-bone", "bare-metal", "bare-minimum", "meme-based", "meme-themed",
            "bare-bones?", "bare-bones!", "pure-data", "pure-demo@example.com", "bare-no@example.com", "pure-demo_config",
            "domesticates", "forbearance", "prohibitions", "restore",
        })
        {
            var k = new Keyboard(direct: true, directAutoDetect: true);
            for (var i = 0; i < word.Length; i++)
            {
                k.Type(word[i].ToString());
                Assert.True(k.Direct, $"{word[..(i + 1)]}: 英数のまま");
                Assert.Equal(word[..(i + 1)], k.Host.Document, "打った文字はすぐ入力欄に届く");
            }

            k.Type("\n");
            Assert.Equal($"{word}\n", k.Host.Document, "英単語の後の Enter は改行する");
            k.Type("konnnichiha\n");
            Assert.Equal($"{word}\nこんにちは", k.Host.Document);
        }
    }
    [Test]
    public static void Issue2219_DirectModeKeepsEnglishAfterAPause()
    {
        foreach (var (prefix, suffix) in new[] { ("acc", "ommodate"), ("mem", "orandum") })
        {
            var k = new Keyboard(direct: true, directAutoDetect: true);
            k.Type(prefix);
            k.Wait(950);
            k.Type(suffix + "\n");
            Assert.True(k.Direct, prefix + suffix);
            Assert.Equal(prefix + suffix + "\n", k.Host.Document);
        }
    }
    [Test]
    public static void Issue2219_DirectModeAllowsExplicitSwitchAfterEnglishVerdict()
    {
        var k = new Keyboard(direct: true, directAutoDetect: true);
        k.Type("temo");
        k.Press(ToggleShortcut.Hankaku);
        Assert.True(!k.Direct, "半角/全角 で日本語になる");
        Assert.Equal("temo", k.Host.Document, "すでに入力した英字はそのまま");
    }
    [Test]
    public static void Issue2219_DirectModeDetectsJapaneseAfterPunctuation()
    {
        foreach (var prefix in new[] { "home-", "data,", "home.", "off-" })
        {
            var k = new Keyboard(direct: true, directAutoDetect: true);
            k.Type(prefix);
            Assert.Equal(prefix, k.Host.Document);
            Assert.True(k.Direct, prefix);
            k.Type("konnnichiha\n");
            Assert.Equal(prefix + "こんにちは", k.Host.Document);
        }
    }
    [Test]
    public static void Issue2219_DirectModeKeepsJapaneseDictionaryMatches()
    {
        foreach (var (keys, expected) in new[]
        {
            ("inu", "いぬ"),
            ("inuga", "いぬが"),
            ("inuwo", "いぬを"),
            ("inuwokau", "いぬをかう"),
        })
        {
            var k = new Keyboard(direct: true, directAutoDetect: true);
            k.Type(keys + "\n");
            Assert.Equal(expected, k.Host.Document, keys);
        }
    }
    [Test]
    public static void Issue1650_DomainDictionariesOfferTerms()
    {
        // #1650: 分野の辞書 (医療・情報・駅名・固有名詞・人名) の語を候補に出す
        var dictionary = CandidateDictionary.Load(null);
        Assert.True(dictionary.LookupDomain("せんたんきょだいしょう").Contains("先端巨大症"), "医療 (JMED-DICT)");
        Assert.True(dictionary.LookupDomain("いくせいしゃけん").Contains("育成者権"), "情報 (IDiME)");
        Assert.True(dictionary.LookupDomain("あいづかのうえき").Contains("会津加納駅"), "駅名 (SKK)");
        Assert.True(dictionary.LookupDomain("せんたんきょだいしょうの").Contains("先端巨大症の"), "助詞が付いても");
        Assert.True(dictionary.LookupDomain("どくにんせい").Contains("独任制"), "一般の語 (SudachiDict)");
        Assert.True(dictionary.LookupDomain("ちゅうえつぱるぷ").Contains("中越パルプ"), "固有名詞 (SudachiDict)");
        Assert.True(dictionary.LookupDomain("あまみぐんとうしんこうかいはつとくべつそちほう").Contains("奄美群島振興開発特別措置法"), "法令名 (e-Gov)");
        // 法令名: 題名の大きい ツ (マツサージ) は、ふだん打つ読み (まっさーじ) でも引ける。読みが改題前の題名のままの法律は入れない
        Assert.True(dictionary.LookupDomain("あんままっさーじしあつしはりしきゆうしとうにかんするほうりつ").Count > 0, "あんままっさーじ…");
        Assert.True(dictionary.LookupDomain("おきなわけんにおけるちゅうりゅうぐんようちのへんかんにともなうとくべつそちにかんするほうりつ").Count == 0, "改題前の読み");
        // 異表記 (洗ひざらし) は入れない
        Assert.True(!dictionary.LookupDomain("あらいざらし").Contains("洗ひざらし"), "異表記");
        // 逆向き: よく使う語の読みには分野の語を足さない (きょう → 京・恭 が ひらがな より前に出ていた)
        Assert.Equal(0, dictionary.LookupDomain("きょう").Count);
        Assert.Equal(0, dictionary.LookupDomain("あい").Count);
    }
    [Test]
    public static void Issue1650_DomainTermsComeAfterEverydayCandidates()
    {
        // 分野の語は、使わない人には要らない候補なので、ふだんの候補 (変換エンジンの答え・ひらがな・カタカナ) を後ろに押さない
        var k = new Keyboard();
        k.Type("sentankyodaishou ");
        var shown = k.Host.View!.Candidates.ToList();
        Assert.Equal("せんたんきょだいしょう,センタンキョダイショウ,ｾﾝﾀﾝｷｮﾀﾞｲｼｮｳ,先端巨大症", string.Join(",", shown.Take(4)), string.Join(" ", shown));
    }
    [Test]
    public static void Issue409_TanomeOffersBirthdaySlang()
    {
        var dictionary = CandidateDictionary.Load(null);
        Assert.True(dictionary.Lookup("たんおめ").Contains("誕おめ"), "たんおめ → 誕おめ");
    }
    [Test]
    public static void Issue537_ProcrasticleStaysEnglish()
    {
        var k = new Keyboard();
        k.Type("procrasticle");
        Assert.Equal("procrasticle", k.Showing);
        k.Type("\n");
        Assert.Equal("procrasticle", k.Host.Document);
    }
    [Test]
    public static void Issue2208_Issue1483_NasalAndTeruAfterNounDoNotSplitEnglish()
    {
        // ん・てる は活用しない語の後ろに付かないので、ローマ字として読める英単語 (main) を まい|ん・まい|のち|てる に割らない
        AssertCommitted(("mainkannsuu", "mainかんすう"), ("mainochiteru", "mainおちてる"), ("masterochita", "masterおちた"),
            ("maintabeta", "mainたべた"), ("renderkannsuu", "renderかんすう"));
        // 逆向き: 活用した形の後ろの ん・てる と、英単語にならない日本語はそのまま
        AssertCommitted(("mainichi", "まいにち"), ("maikin", "まいきん"), ("tabeteru", "たべてる"), ("yatteru", "やってる"),
            ("tabechau", "たべちゃう"), ("ikan", "いかん"), ("wakaran", "わからん"), ("ikunda", "いくんだ"), ("jan", "じゃん"), ("adon", "あどん"),
            ("mainkurafuto", "まいんくらふと"), ("mainsui-pa-", "まいんすいーぱー"), ("maindo", "まいんど"));
    }
    [Test]
    public static void Issue2411_AptAndRpmSubcommandsStayEnglish()
    {
        // apt・rpm のサブコマンド・オプションは英字のまま (issue #2411)
        AssertCommitted(("autoremove", "autoremove"), ("aptnoautoremove", "aptのautoremove"), ("autopurge", "autopurge"), ("autoclean", "autoclean"),
            ("build-dep", "build-dep"), ("gencaches", "gencaches"), ("rdepends", "rdepends"), ("madison", "madison"),
            ("unhold", "unhold"), ("unholdsuru", "unholdする"), ("showauto", "showauto"), ("unmarkauto", "unmarkauto"), ("del", "del"),
            ("checksig", "checksig"), ("delsign", "delsign"), ("setugids", "setugids"), ("nodeps", "nodeps"), ("nosignature", "nosignature"),
            ("nodigest", "nodigest"), ("docfiles", "docfiles"), ("noscripts", "noscripts"), ("notriggers", "notriggers"),
            ("noplugins", "noplugins"), ("nofiledigest", "nofiledigest"), ("nobuild", "nobuild"), ("undefine", "undefine"));
        // 逆向き: 綴りの似たかなの語は今までどおり
        AssertCommitted(("autoninaru", "あうとになる"), ("auto", "あうと"), ("deppa", "でっぱ"), ("depa-to", "でぱーと"), ("unmei", "うんめい"), ("unmetiyasu", "うんめちやす"),
            ("undou", "うんどう"), ("genki", "げんき"), ("madoguti", "まどぐち"), ("deru", "でる"), ("nodo", "のど"), ("nodeha", "のでは"),
            ("nosete", "のせて"), ("nobiru", "のびる"), ("dokode", "どこで"), ("settei", "せってい"), ("siguma", "しぐま"),
            ("depatika", "でぱちか"), ("depozitto", "でぽじっと"), ("andepandann", "あんでぱんだん"), ("unmetyaumai", "うんめちゃうまい"));
    }
    [Test]
    public static void Issue1132_ShortEnglishThenJapanese()
    {
        // 短い英単語の後ろが読める日本語でも、#537 の補正で全文英字に戻っていた。
        foreach (var live in new[] { false, true })
        {
            foreach (var (typed, expected) in new[]
            {
                ("usbtunaide", "usbつないで"), ("usbtsunaide", "usbつないで"),
                ("USBtunaide", "USBつないで"), ("pctunaide", "pcつないで"),
                ("usbsuru", "usbする"), ("usbtsukatte", "usbつかって"),
                ("usbnuite", "usbぬいて"), ("usbwotunaide", "usbをつないで"),
                ("hdmitunaide", "hdmiつないで"),
            })
            {
                var message = $"{typed} (ライブ変換: {live})";
                var k = new Keyboard(live: live);
                k.Type(typed);
                Assert.Equal(expected, k.Showing, message + " 表示");
                k.Type("\n");
                Assert.Equal(expected, k.Host.Document, message + " Enter");

                k = new Keyboard(live: live);
                k.Type(typed + " ");
                Assert.True(k.Host.View?.Converting == true, message + " Space で変換を始める");
                k.Type("\n");
                Assert.Equal(expected, k.Host.Document, message + " Space → Enter");
            }
        }
    }
    [Test]
    public static void Issue1132_ShortEnglishThenPendingJapanese()
    {
        foreach (var live in new[] { false, true })
        {
            foreach (var (typed, showing, committed) in new[]
            {
                ("usbtun", "usbつん", "usbつん"),
                ("usbtsukatt", "usbつかっt", "usbつかっt"),
            })
            {
                var message = $"{typed} (ライブ変換: {live})";
                var k = new Keyboard(live: live);
                k.Type(typed);
                Assert.Equal(showing, k.Showing, message + " 入力途中");
                k.Type("\n");
                Assert.Equal(committed, k.Host.Document, message + " Enter");

                k = new Keyboard(live: live);
                k.Type(typed + " ");
                if (committed.All(char.IsAsciiLetter))
                {
                    Assert.True(k.Host.View?.Converting != true, message + " Space で英字を確定する");
                    Assert.Equal(committed + " ", k.Host.Document, message + " Space");
                }
                else
                {
                    Assert.True(k.Host.View?.Converting == true, message + " Space で日本語を変換する");
                    k.Type("\n");
                    Assert.Equal(committed, k.Host.Document, message + " Space → Enter");
                }
            }
        }
    }
    [Test]
    public static void Issue1132_ReadableEnglishAfterShortPrefix()
    {
        // pro + なて と読めても、pronate は英単語の一覧にあるので英字のまま
        var k = new Keyboard();
        k.Type("pronate");
        Assert.Equal("pronate", k.Showing);
        k.Type("\n");
        Assert.Equal("pronate", k.Host.Document);
    }
    [Test]
    public static void Issue2705_RareEnglishWordStaysEnglish()
    {
        // #2705: あまり使わない英単語 (SCOWL の大きさ 80 の interrobang) が インてっろbang になっていた
        foreach (var (typed, expected) in new[] { ("interrobang", "interrobang"), ("interrobangwotukau", "interrobangをつかう") })
        {
            var k = new Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, typed);
        }
    }
    [Test]
    public static void Issue505_LiveConvertIgnoresSymbolsInLength()
    {
        var k = new Keyboard(live: true);
        k.Type("na~~~\n");
        Assert.Equal("な～～～", k.Host.Document);
    }
    [Test]
    public static void Issue653_ShotaOffersKatakana()
    {
        var dictionary = CandidateDictionary.Load(null);
        Assert.True(dictionary.Lookup("しょた").Contains("ショタ"), "しょた → ショタ");
    }
    [Test]
    public static void Issue654_LatticeOffersKatakana()
    {
        var dictionary = CandidateDictionary.Load(null);
        Assert.True(dictionary.Lookup("らてぃす").Contains("ラティス"), "らてぃす → ラティス");
    }
    [Test]
    public static void Issue706_AonishikiOffersName()
    {
        var dictionary = CandidateDictionary.Load(null);
        Assert.True(dictionary.Lookup("あおにしき").Contains("安青錦"), "あおにしき → 安青錦");
    }
    [Test]
    public static void Issue710_UserDictionaryAcceptsOneCharacterReading()
    {
        var dictionary = new UserDictionary(null);
        Assert.True(dictionary.Add("お", "お父さん") is null, "1 文字の読みも登録できる");
        Assert.True(dictionary.Add("", "記") is not null, "空の読みは登録できない");
        Assert.Equal("お父さん", dictionary.EngineWords().Words.Single(w => w.Reading == "お").Word, "Mozc に渡す");
    }
    [Test]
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
    [Test]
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
    [Test]
    public static void Issue515_F10FirstPressCanStayAsTyped()
    {
        var k = new Keyboard { AlphanumericKeyStartsAsTyped = true };
        k.Type("hello");
        k.Press(VirtualKeys.F10);
        Assert.Equal("hello", k.Showing, "1 回目は打ったまま");
        k.Press(VirtualKeys.F10);
        Assert.Equal("HELLO", k.Showing);
        k.Press(VirtualKeys.F10);
        Assert.Equal("Hello", k.Showing);
        var kana = new Keyboard { AlphanumericKeyStartsAsTyped = true };
        kana.Type("hoge");
        kana.Press(VirtualKeys.F6);
        kana.Press(VirtualKeys.F10);
        Assert.Equal("hoge", kana.Showing, "かなに見えているときも 1 回目は打ったまま");
    }
    [Test]
    public static void Issue443_ParenthesesCanBeFullWidth()
    {
        var k = new Keyboard { FullWidthParentheses = true };
        k.Type("kyouha(nihongo)\n");
        Assert.Equal("きょうは（にほんご）", k.Host.Document, "日本語の中");
        var after = new Keyboard { FullWidthParentheses = true };
        after.Type("Google(kensaku)\n");
        Assert.Equal("Google（けんさく）", after.Host.Document, "英字の直後でも全角");
        var normal = new Keyboard();
        normal.Type("kyouha(nihongo)\n");
        Assert.Equal("きょうは(にほんご)", normal.Host.Document, "OFF は今までどおり");
    }
    [Test]
    public static void Issue502_SymbolStyleCanBeChosen()
    {
        var k = new Keyboard { SquareBrackets = true, Slash = Meltype.Config.SlashStyle.FullWidth };
        k.Type("[nihongo]aiueo/kakikukeko\n");
        Assert.Equal("［にほんご］あいうえお／かきくけこ", k.Host.Document);
        var normal = new Keyboard();
        normal.Type("[nihongo]\n");
        Assert.Equal("「にほんご」", normal.Host.Document, "OFF は今までどおり");
    }
    [Test]
    public static void Issue495_MoreThanThreeSlashesExtendTheEllipsis()
    {
        var expected = new[] { (3, "…"), (4, "……"), (6, "……"), (7, "………") };
        foreach (var (count, ellipsis) in expected)
        {
            var k = new Keyboard();
            k.Type("naruhodo" + new string('/', count) + "\n");
            Assert.Equal("なるほど" + ellipsis, k.Host.Document, $"/ を {count} 個");
        }
    }
    [Test]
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
    [Test]
    public static void Issue670_EscRevertsOnlyTheSelectedClause()
    {
        var k = new Keyboard { EscRevertsSelectedClause = true };
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        Assert.Equal("単位を取る", string.Concat(k.Host.View!.Clauses!), "文節に分かれて変換");
        k.Press(VirtualKeys.Escape);
        Assert.True(k.Host.View!.Converting, "変換は続く");
        Assert.Equal("たんいを取る", string.Concat(k.Host.View!.Clauses!), "選んでいる文節だけひらがなに");
        k.Press(VirtualKeys.Escape);
        Assert.True(!k.Host.View!.Converting, "もうひらがなの文節なら、今までどおり変換をやめる");
    }
    [Test]
    public static void Issue678_FunctionKeysCanAffectOnlyTheSelectedClause()
    {
        var k = new Keyboard { FunctionKeysAffectSelectedClause = true };
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        Assert.Equal("単位を取る", string.Concat(k.Host.View!.Clauses!));
        k.Press(VirtualKeys.F7);
        Assert.True(k.Host.View!.Converting, "変換は続く");
        Assert.Equal("タンイヲ取る", string.Concat(k.Host.View!.Clauses!), "選んでいる文節だけカタカナ");
        k.Press(VirtualKeys.F6);
        Assert.Equal("たんいを取る", string.Concat(k.Host.View!.Clauses!), "F6 でひらがな");
    }
    [Test]
    public static void Issue678_FunctionKeysStillAffectOnlyTheSelectedClauseAfterExtending()
    {
        // 文節の長さを変えると、その文節の打った英字が分からなくなり、F9 / F10 が文全体に効いていた
        foreach (var (vk, expected) in new[] { (VirtualKeys.F10, "3e4wotuka"), (VirtualKeys.F9, "３ｅ４ｗｏｔｕｋａ") })
        {
            var k = new Keyboard { FunctionKeysAffectSelectedClause = true };
            k.Type("m3e4wotukau ");
            k.Press(VirtualKeys.Right);
            ShiftArrow(k, VirtualKeys.Left);
            ShiftArrow(k, VirtualKeys.Left);
            ShiftArrow(k, VirtualKeys.Right);
            var before = k.Host.View!.Clauses!;
            Assert.Equal("m|3え4をつか|う", string.Join("|", before), "縮めた文節を伸ばす");
            k.Press(vk);
            Assert.True(k.Host.View!.Converting, "変換は続く");
            Assert.Equal($"m|{expected}|う", string.Join("|", k.Host.View!.Clauses!), "選んだ文節だけが英字になる");
        }
    }
    [Test]
    public static void Issue678_FunctionKeysStillAffectOnlyTheSelectedClauseAfterShrinking()
    {
        foreach (var (vk, expected) in new[] { (VirtualKeys.F10, "3e4wotuka"), (VirtualKeys.F9, "３ｅ４ｗｏｔｕｋａ") })
        {
            var k = new Keyboard { FunctionKeysAffectSelectedClause = true };
            k.Type("m3e4wotukau ");
            k.Press(VirtualKeys.Right);
            ShiftArrow(k, VirtualKeys.Left);
            var before = k.Host.View!.Clauses!;
            Assert.Equal("m|3え4をつか|う", string.Join("|", before), "後ろの文節が縮む");
            k.Press(vk);
            Assert.True(k.Host.View!.Converting, "変換は続く");
            Assert.Equal($"m|{expected}|う", string.Join("|", k.Host.View!.Clauses!), "選んだ文節だけが英字になる");
        }
    }
    [Test]
    public static void Issue678_FunctionKeysDoNothingWhenTheTypedLettersOfTheClauseAreUnknown()
    {
        // きゃ を き|ゃ に分けると、打った英字 (kya) を文節に割り当てられない。文全体には効かせない
        var k = new Keyboard { FunctionKeysAffectSelectedClause = true };
        k.Type("kyakuwotoru ");
        k.Press(VirtualKeys.Left);
        for (var i = 0; i < 6 && k.Host.View!.Clauses![0] != "き"; i++) ShiftArrow(k, VirtualKeys.Left);
        var before = k.Host.View!.Clauses!.ToArray();
        Assert.Equal("き", before[0], "先頭の文節が き だけになる");
        k.Press(VirtualKeys.F10);
        Assert.True(k.Host.View!.Converting, "変換は続く");
        Assert.Equal(string.Concat(before), string.Concat(k.Host.View!.Clauses!), "どの文節も変わらない");
    }
    [Test]
    public static void Issue678_FunctionKeysAffectOnlyTheSelectedEnglishClause()
    {
        foreach (var (vk, expected) in new[] { (VirtualKeys.F9, "ｇｏｏｇｌｅ"), (VirtualKeys.F7, "ゴオgェ") })
        {
            var k = new Keyboard { FunctionKeysAffectSelectedClause = true };
            k.Type("nihongowogoogleto ");
            k.Press(VirtualKeys.Right);
            Assert.Equal("にほんごを|google|と", string.Join("|", k.Host.View!.Clauses!), "2 番目の英語の文節を選ぶ");
            k.Press(vk);
            Assert.True(k.Host.View!.Converting, "変換は続く");
            Assert.Equal($"にほんごを|{expected}|と", string.Join("|", k.Host.View!.Clauses!), "選んだ英語の文節だけが変わる");
        }
    }
    [Test]
    public static void Issue599_CtrlKLResizeTheClause()
    {
        var k = new Keyboard { ControlKeys = Meltype.Config.ControlKeyLayout.Atok };
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        Assert.Equal("単位を取る", string.Concat(k.Host.View!.Clauses!));
        k.Key(VirtualKeys.LControl);
        k.Key('K');
        k.Key('K', up: true);
        k.Key(VirtualKeys.LControl, up: true);
        var shrunk = string.Concat(k.Host.View!.Clauses!);
        Assert.True(k.Host.View!.Converting && shrunk != "単位を取る", "Ctrl+K で文節が縮む: " + shrunk);
    }
    [Test]
    public static void Issue2012_ShiftArrowResizesTheClause()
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
    [Test]
    public static void Issue2012_CtrlAloneKeepsTheComposition()
    {
        // 変換中に Ctrl を押した瞬間に確定され、Ctrl+K / L で文節の長さを変えられなかった
        foreach (var typed in new[] { "aiueo", "aiueo " })
        {
            var k = new Keyboard();
            k.Type(typed);
            var showing = k.Showing;
            k.Key(VirtualKeys.LControl);
            k.Key(VirtualKeys.LControl, up: true);
            Assert.Equal(showing, k.Showing, typed);
            Assert.Equal("", k.Host.Document, "確定しない: " + typed);
        }
    }
    [Test]
    public static void Issue493_ShiftEnterCommitsUpToTheSelectedClause()
    {
        var k = new Keyboard { PartialCommit = true };
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        Assert.Equal("単位を取る", string.Concat(k.Host.View!.Clauses!));
        k.Host.PhysicalShift = true;
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Return);
        k.Key(VirtualKeys.LShift, up: true);
        k.Host.PhysicalShift = false;
        Assert.Equal("単位を", k.Host.Document, "選んでいる文節までを確定");
        Assert.Equal("とる", k.Showing, "残りは未確定のまま");
        k.Type("\n");
        Assert.Equal("単位をとる", k.Host.Document);
    }
    [Test]
    public static void Issue339_JikouOffersSeasonalGreetings()
    {
        var k = new Keyboard(now: () => new DateTime(2026, 10, 9));
        k.Type("jikou ");
        var candidates = k.Host.View!.Candidates;
        Assert.True(candidates.Contains("秋冷の候") && candidates.Contains("拝啓　秋冷の候、"), "10 月の時候の挨拶: " + string.Join(",", candidates));
        var spring = new Keyboard(now: () => new DateTime(2026, 4, 3));
        spring.Type("jikou ");
        Assert.True(spring.Host.View!.Candidates.Contains("陽春の候"), "4 月");
    }
    [Test]
    public static void Issue340_TraditionalUnitsOfferMetricSize()
    {
        Assert.Equal("3尺|約90.91cm", string.Join("|", TraditionalUnitConversion.Candidates("3しゃく")!), "3 尺");
        Assert.Equal("1坪|約3.31㎡", string.Join("|", TraditionalUnitConversion.Candidates("1つぼ")!), "1 坪");
        Assert.Equal("2貫|約7.5kg", string.Join("|", TraditionalUnitConversion.Candidates("2かん")!), "2 貫");
        Assert.True(TraditionalUnitConversion.Candidates("かん") is null, "数字が無ければ対象外");
        var k = new Keyboard();
        k.Type("3syaku ");
        Assert.True(k.Host.View!.Candidates.Contains("3尺") && k.Host.View.Candidates.Contains("約90.91cm"), string.Join(",", k.Host.View.Candidates));
    }
    [Test]
    public static void Issue349_DeleteForgetsTheSelectedPrediction()
    {
        var phrases = new PhraseHistory(null);
        var k = new Keyboard(predictor: new Predictor(phrases, null, null));
        k.Type("kyou ");
        k.Press(VirtualKeys.Return);
        k.Type("kyo");
        Assert.True(k.Host.View!.Predictions?.Contains("今日") == true, "予測の候補に出る");
        k.Press(VirtualKeys.Tab);
        k.Press(0x2E); // Delete
        Assert.True(!phrases.StartingWith("kyo").Contains("今日") && !phrases.StartingWith("きょ").Contains("今日"), "学習から消える");
        Assert.True(k.Host.View!.Predictions?.Contains("今日") != true, "予測の候補から消える");
    }
    [Test]
    public static void Issue643_MacControlKeysConvertLikeKotoeri()
    {
        var k = new Keyboard { ControlKeys = Meltype.Config.ControlKeyLayout.Mac };
        k.Type("toukyou");
        k.Key(VirtualKeys.LControl);
        k.Key('K');
        k.Key('K', up: true);
        k.Key(VirtualKeys.LControl, up: true);
        Assert.Equal("トウキョウ", k.Showing, "Control+K でカタカナ");
        k.Key(VirtualKeys.LControl);
        k.Key('J');
        k.Key('J', up: true);
        k.Key(VirtualKeys.LControl, up: true);
        Assert.Equal("とうきょう", k.Showing, "Control+J でひらがな");
        var normal = new Keyboard();
        normal.Type("toukyou");
        normal.Key(VirtualKeys.LControl);
        normal.Key('K');
        normal.Key('K', up: true);
        normal.Key(VirtualKeys.LControl, up: true);
        Assert.True(normal.Showing != "トウキョウ", "OFF は今までどおり");
    }
    [Test]
    public static void Issue821_LongJapaneseWithTwoCamelCaseNames()
    {
        var k = new Keyboard();
        k.Type("korewoiPhonedesatueisi,YouTubeniappuro-dosiyou");
        Assert.Equal("これをiPhoneでさつえいし、YouTubeにあっぷろーどしよう", k.Showing, "iPhone と YouTube を含む長い文も日本語");
    }
    [Test]
    public static void Issue822_826_AutoclickerAndExtStayEnglish()
    {
        var k = new Keyboard();
        k.Type("autoclicker");
        Assert.Equal("autoclicker", k.Showing, "autoclicker は英字");
        var e = new Keyboard();
        e.Type("ext");
        Assert.Equal("ext", e.Showing, "ext は英字");
    }
    [Test]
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
    [Test]
    public static void Issue63_ControlKeysCanBeBound()
    {
        var k = new Keyboard { ControlKeyBindings = "T=F7; Y=F6" };
        k.Type("toukyou");
        k.Key(VirtualKeys.LControl);
        k.Key('T');
        k.Key('T', up: true);
        k.Key(VirtualKeys.LControl, up: true);
        Assert.Equal("トウキョウ", k.Showing, "Control+T = F7 (カタカナ)");
        k.Key(VirtualKeys.LControl);
        k.Key('Y');
        k.Key('Y', up: true);
        k.Key(VirtualKeys.LControl, up: true);
        Assert.Equal("とうきょう", k.Showing, "Control+Y = F6 (ひらがな)");
    }
    [Test]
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
    [Test]
    public static void Issue209_MicrosoftImeControlKeysCanBeBound()
    {
        // #209: 使い方 (docs/USAGE.md) に書いた、Microsoft IME と同じ割り当て。Ctrl+O は「Control キーの割り当て」の F10 より、個別の割り当ての F8 を優先する
        foreach (var (letter, expected) in new[] { ('U', "とうきょう"), ('I', "トウキョウ"), ('O', "ﾄｳｷｮｳ"), ('P', "ｔｏｕｋｙｏｕ"), ('T', "toukyou") })
        {
            var k = new Keyboard { ControlKeyBindings = "U=F6;I=F7;O=F8;P=F9;T=F10" };
            k.Type("toukyou");
            k.Key(VirtualKeys.LControl);
            k.Key(letter);
            k.Key(letter, up: true);
            k.Key(VirtualKeys.LControl, up: true);
            Assert.Equal(expected, k.Showing, $"Control+{letter}");
        }
    }
    [Test]
    public static void Issue62_ConsonantAbbreviationOffersWord()
    {
        var k = new Keyboard { ConsonantAbbreviations = true };
        k.Type("ast ");
        var candidates = k.Host.View!.Candidates;
        Assert.True(candidates.Contains("明日"), "ast → 明日: " + string.Join(",", candidates));
        // 設定が OFF (既定) なら、略入力の候補は出さない
        var off = new Keyboard();
        off.Type("ast ");
        Assert.True(off.Host.View is null || !off.Host.View.Candidates.Contains("明日"), "OFF は出さない");
    }
    [Test]
    public static void Issue295_CalculatorOffersResult()
    {
        Assert.Equal("7", Calculator.Evaluate("1+2*3"), "掛け算が先");
        Assert.Equal("9", Calculator.Evaluate("(1+2)*3="), "括弧と末尾の =");
        Assert.Equal("0.5", Calculator.Evaluate("1/2"), "小数");
        Assert.True(Calculator.Evaluate("1/0") is null && Calculator.Evaluate("123") is null && Calculator.Evaluate("1+") is null, "割れない・式でない・途中は null");
        var k = new Keyboard { CalculatorCandidates = true };
        k.Type("1+2*3 ");
        Assert.True(k.Host.View!.Candidates.Contains("7") && k.Host.View.Candidates.Contains("1+2*3=7"), string.Join(",", k.Host.View.Candidates));
        var off = new Keyboard();
        off.Type("1+2*3 ");
        Assert.True(off.Host.View is null || !off.Host.View.Candidates.Contains("7"), "OFF は候補に出さない");
    }
    [Test]
    public static void Issue1403_CalculatorOffersPower()
    {
        Assert.Equal("1024", Calculator.Evaluate("2^10"), "べき乗");
        Assert.Equal("1024", Calculator.Evaluate("2＾10"), "全角の＾");
        Assert.Equal("512", Calculator.Evaluate("2^3^2"), "右結合");
        Assert.Equal("27", Calculator.Evaluate("3*6^2/4"), "べき乗は乗除より優先");
        Assert.Equal("-1024", Calculator.Evaluate("-2^10"), "符号より累乗優先");
        Assert.Equal("1024", Calculator.Evaluate("(-2)^10"), "括弧で括った場合");
        Assert.Equal("0.5", Calculator.Evaluate("2^-1"), "負の指数");
        Assert.Equal("1", Calculator.Evaluate("0^0"), "0^0 は 1");
        Assert.Equal("95367431640625", Calculator.Evaluate("5^20"), "10^15 未満は出す");
        Assert.True(Calculator.Evaluate("10^15") is null, "大きすぎる結果は出さない");
        Assert.True(Calculator.Evaluate("2^") is null && Calculator.Evaluate("^2") is null && Calculator.Evaluate("(-2)^0.5") is null, "途中・虚数は null");
        var k = new Keyboard { CalculatorCandidates = true };
        k.Type("2^10 ");
        Assert.True(k.Host.View!.Candidates.Contains("1024") && k.Host.View.Candidates.Contains("2^10=1024"), string.Join(",", k.Host.View.Candidates));
        var off = new Keyboard();
        off.Type("2^10 ");
        Assert.True(off.Host.View is null || !off.Host.View.Candidates.Contains("1024"), "OFF は候補に出さない");
    }
    [Test]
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
    [Test]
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
    [Test]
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
    [Test]
    public static void Issue530_ToggleShortcutsAreParsed()
    {
        var list = KeyShortcut.ParseList("Ctrl+Space; Alt+Backquote, Shift+F10, bad+key, Muhenkan");
        Assert.Equal(4, list.Count, "読める 4 つだけ");
        Assert.True(list[0].Matches(0x20, true, false, false, false) && !list[0].Matches(0x20, false, false, false, false), "Ctrl+Space");
        Assert.True(list[1].Matches(0xC0, false, true, false, false), "Alt+Backquote");
        Assert.True(list[2].Matches(0x79, false, false, true, false), "Shift+F10");
        Assert.True(list[3].Matches(0x1D, false, false, false, false), "Muhenkan");
        Assert.Equal(0, KeyShortcut.ParseList("").Count, "空");
        // #955: CapsLock・JIS の 英数 キーも書ける
        Assert.True(KeyShortcut.TryParse("Shift+CapsLock", out var caps) && caps.Matches(0x14, false, false, true, false), "Shift+CapsLock");
        Assert.True(KeyShortcut.TryParse("Eisu", out var eisu) && eisu.Matches(0xF0, false, false, false, false), "Eisu");
        Assert.True(!KeyShortcut.TryParse("Ctrl+", out _) && !KeyShortcut.TryParse("A+B", out _), "キーが無い・2 つ");
    }
    [Test]
    public static void Issue291_HashNumberOffersGitHubTitle()
    {
        var titles = new GitHubIssueTitles((repository, number) => Task.FromResult<string?>(repository == "yksr-melt/Meltype" && number == 123 ? "変換ボックスが隠れる" : null));
        var k = new Keyboard { GitHubRepository = "yksr-melt/Meltype", GitHubTitles = titles };
        k.Type("#123 ");
        var candidates = k.Host.View!.Candidates;
        Assert.True(candidates.Contains("#123 変換ボックスが隠れる") && candidates.Contains("yksr-melt/Meltype#123"), string.Join(",", candidates));
        Assert.True(GitHubIssueTitles.IsRepository("a-b/c_d.e") && !GitHubIssueTitles.IsRepository("a/b/c") && !GitHubIssueTitles.IsRepository("a b/c"), "リポジトリの形");
        Assert.True(new GitHubIssueTitles((_, _) => throw new InvalidOperationException()).Lookup("a/b", 1) is null, "失敗は null");
        // 調べられなかった番号 (404・レート制限) は、しばらくしたらもう一度調べる。ずっと覚えて二度と調べない、ということはしない
        var calls = 0;
        long clock = 0;
        var retry = new GitHubIssueTitles((_, _) => Task.FromResult<string?>(++calls == 1 ? null : "直った"), () => clock);
        Assert.True(retry.Lookup("a/b", 7) is null, "1 回目は調べられなかった");
        Assert.True(retry.Lookup("a/b", 7) is null && calls == 1, "すぐには調べ直さない");
        clock += 61_000;
        retry.Lookup("a/b", 7); // 期限が切れたので覚えたものを捨てる
        Assert.Equal("直った", retry.Lookup("a/b", 7) ?? "(調べ直さなかった)", "しばらくしたら調べ直す");
        // 調べている途中は、最初の 1 回だけ待つ (打鍵のたびに UI スレッドを止めない)
        var slow = new GitHubIssueTitles((_, _) => Task.Delay(400).ContinueWith(_ => (string?)"遅い")) { Timeout = TimeSpan.FromMilliseconds(30) };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        slow.Lookup("a/b", 9);
        var first = watch.ElapsedMilliseconds;
        watch.Restart();
        slow.Lookup("a/b", 9);
        Assert.True(first >= 20 && watch.ElapsedMilliseconds < 20, $"最初の 1 回だけ待つ: 1 回目 {first}ms、2 回目 {watch.ElapsedMilliseconds}ms");
    }
    [Test]
    public static void GitHubTitleWithControlCharactersIsNotOffered()
    {
        // タイトルは誰でも決められる。改行・ESC の入ったタイトルは、確定すると入力欄や端末に届くので出さない (#123 だけ出す)
        foreach (var bad in (string[])["行\n2 行目", "題\u001b]0;x\u0007", "題\u009b2J"])
        {
            var titles = new GitHubIssueTitles((_, _) => Task.FromResult<string?>(bad));
            var k = new Keyboard { GitHubRepository = "a/b", GitHubTitles = titles };
            k.Type("#5 ");
            var candidates = k.Host.View!.Candidates;
            Assert.True(candidates.Contains("#5") && !candidates.Any(c => c.Contains('行') || c.Contains('題')), string.Join(",", candidates));
        }
        // 絵文字 (ZWJ を含む) のタイトルはそのまま出す
        var emoji = new Keyboard { GitHubRepository = "a/b", GitHubTitles = new GitHubIssueTitles((_, _) => Task.FromResult<string?>("👩‍💻 修正")) };
        emoji.Type("#6 ");
        Assert.True(emoji.Host.View!.Candidates.Contains("#6 👩‍💻 修正"), string.Join(",", emoji.Host.View.Candidates));
    }
    [Test]
    public static void Issue865_HashNumberIsOneClause()
    {
        // #123 は # と 123 を別々の文節に変換しない (タイトルが無い・リポジトリが空でも)
        var k = new Keyboard();
        k.Type("#123 ");
        Assert.True(k.Host.View is { } view && view.Candidates.Contains("#123") && view.Candidates.Contains("＃１２３"), string.Join(",", k.Host.View?.Candidates ?? []));
        var none = new Keyboard { GitHubRepository = "a/b", GitHubTitles = new GitHubIssueTitles((_, _) => Task.FromResult<string?>(null)) };
        none.Type("#45 ");
        Assert.True(none.Host.View is { } v && v.Candidates.Contains("#45"), string.Join(",", none.Host.View?.Candidates ?? []));
    }
    [Test]
    public static void Issue1934_GitHubTitlesNeedOnlyTheRepository()
    {
        // リポジトリが書いてあれば出す。空なら問い合わせない (ON/OFF の項目は消した)
        var asked = 0;
        var titles = new GitHubIssueTitles((_, _) => { asked++; return Task.FromResult<string?>("タイトル"); });
        var empty = new Keyboard { GitHubTitles = titles };
        empty.Type("#12 ");
        Assert.True(asked == 0 && empty.Host.View is { } view && !view.Candidates.Any(c => c.Contains("タイトル", StringComparison.Ordinal)), string.Join(",", empty.Host.View?.Candidates ?? []));
        var set = new Keyboard { GitHubRepository = "a/b", GitHubTitles = titles };
        set.Type("#12 ");
        Assert.True(set.Host.View is { } shown && shown.Candidates.Contains("#12 タイトル"), string.Join(",", set.Host.View?.Candidates ?? []));
    }
    [Test]
    public static void Issue866_GitHubRepositorySettingIsNormalized()
    {
        // 設定のリポジトリは、空白・URL・.git が付いていても「所有者/名前」として問い合わせる
        foreach (var setting in (string[])[" yksr-melt/Meltype ", "https://github.com/yksr-melt/Meltype", "github.com/yksr-melt/Meltype.git", "https://github.com/yksr-melt/Meltype/issues/1"])
        {
            Assert.Equal("yksr-melt/Meltype", GitHubIssueTitles.Normalize(setting), setting);
            var titles = new GitHubIssueTitles((repository, number) => Task.FromResult<string?>(repository == "yksr-melt/Meltype" && number == 866 ? "候補に出ない" : null));
            var k = new Keyboard { GitHubRepository = setting, GitHubTitles = titles };
            k.Type("#866 ");
            var candidates = k.Host.View?.Candidates ?? [];
            Assert.True(candidates.Contains("#866 候補に出ない") && candidates.Contains("yksr-melt/Meltype#866"), setting + ": " + string.Join(",", candidates));
        }
    }
    [Test]
    public static void Issue281_ClipboardTextIsOfferedOnlyWhenEnabled()
    {
        var k = new Keyboard { ClipboardCandidates = true };
        k.Host.ClipboardText = "  コピーした語  ";
        k.Type("kurippubo-do ");
        Assert.True(k.Host.View!.Candidates.Contains("コピーした語"), "候補に出る: " + string.Join(",", k.Host.View.Candidates));
        var off = new Keyboard();
        off.Host.ClipboardText = "コピーした語";
        off.Type("kurippubo-do ");
        Assert.True(off.Host.View is null || !off.Host.View.Candidates.Contains("コピーした語"), "OFF はクリップボードを読まない");
        Assert.True(TextChars.CandidateLine("a\nb") is null && TextChars.CandidateLine(new string('あ', 257)) is null && TextChars.CandidateLine(" ") is null, "複数行・長い・空は出さない");
    }
    [Test]
    public static void Issue810_PauseHotkeySettingIsParsed()
    {
        // 一時停止 / 再開のホットキーの設定 (Ctrl+Alt+F10) は、切り替えキーの設定と同じ書き方で読む
        var list = KeyShortcut.ParseList("Ctrl+Alt+F10");
        Assert.Equal(1, list.Count);
        Assert.True(list[0].Matches(0x79, true, true, false, false), "Ctrl+Alt+F10");
        Assert.Equal("", new Meltype.Config.Settings().PauseHotkey, "既定は空 (組み込みの Ctrl+Alt+F12)");
    }
    [Test]
    public static void Issue812_CwdThenNihaIsJapanese()
    {
        var k = new Keyboard();
        k.Type("cwdniha\n");
        Assert.Equal("cwdには", k.Host.Document, "cwd + には");
    }
    [Test]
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
    [Test]
    public static void Issue535_OverchoiceStaysEnglish()
    {
        var k = new Keyboard(live: true);
        k.Type("overchoice\n");
        Assert.Equal("overchoice", k.Host.Document);
    }
    [Test]
    public static void Issue1016_PageKeysTurnCandidatePages()
    {
        // #1016: 変換中の PageDown / PageUp で候補の一覧のページを送る (アプリに通して確定しない)
        var many = Enumerable.Range(1, 20).Select(i => "候補" + i).ToArray();
        var k = new Keyboard(moreCandidates: reading => reading == "かわ" ? many : []);
        k.Type("kawa ");
        k.Press(VirtualKeys.PageDown);
        Assert.True(k.Host.View is { Converting: true }, "確定しない");
        var page2 = k.Host.View!.Clauses![0];
        Assert.Equal(k.Host.View.Candidates[9], page2, "次のページの最初の候補");
        k.Press(VirtualKeys.PageUp);
        Assert.Equal(k.Host.View!.Candidates[0], k.Host.View.Clauses![0], "前のページに戻る");
        k.Press(VirtualKeys.PageUp); // 最初のページの前は最後のページ
        Assert.Equal(k.Host.View!.Candidates[(k.Host.View.Candidates.Count - 1) / 9 * 9], k.Host.View.Clauses![0], "最後のページ");
        Assert.Equal("", k.Host.Document, "まだ確定しない");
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
    [Test]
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
    /// <summary>かみは を 神は にする変換エンジン (issue #2701)。</summary>
    private sealed class KamiConverter : TestConverter
    {
        public override string? Convert(string hiragana, string? before) => hiragana switch
        {
            "かみは" => "神は",
            "をいんさつする" => "を印刷する",
            "をつくった" => "を作った",
            _ => null,
        };

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) =>
            Convert(hiragana, before) is { } text ? [new(hiragana, text)] : null;
    }
    [Test]
    public static void Issue2701_JapaneseAcrossEnglishIsAContextCue()
    {
        // #2701: かみは|PDF|をいんさつする の かみは は、英字の後ろの 印刷 を手がかりに 紙は にする (手がかりが無ければ変換エンジンのまま)
        foreach (var live in new[] { false, true })
        {
            foreach (var (typed, expected) in new[] { ("kamihaPDFwoinnsatusuru ", "紙はPDFを印刷する"), ("kamihaPDFwotukutta ", "神はPDFを作った") })
            {
                var k = new Keyboard(live: live, converter: new KamiConverter());
                k.Type(typed);
                Assert.Equal(expected, k.Host.View?.Text, $"{typed}(ライブ変換 {live})");
            }
        }
        // ライブ変換の表示も Space の変換と同じ
        var shown = new Keyboard(live: true, converter: new KamiConverter());
        shown.Type("kamihaPDFwoinnsatusuru");
        Assert.Equal("紙はPDFを印刷する", shown.Showing);
    }
    /// <summary>Deliver を呼ぶまで答えず、最後に頼まれた 1 件だけに答える変換エンジン (Mozc と LatestRequestWorker の代わり)。</summary>
    private sealed class LateKamiConverter : IKanjiConverter
    {
        private readonly HashSet<string> _answered = [];
        private string? _pending;
        public List<string> Requests { get; } = [];

        public IReadOnlyList<ConversionClause>? Convert(ConversionRequest request)
        {
            if (Cached(request) is { } cached) return cached;
            Requests.Add(request.Hiragana);
            _pending = request.Hiragana;
            return null;
        }

        public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request) => _answered.Contains(request.Hiragana)
            ? [new(request.Hiragana, request.Hiragana.Replace("かみ", "神").Replace("いんさつ", "印刷"))]
            : null;

        public bool Deliver()
        {
            if (_pending is not { } reading) return false;
            _pending = null;
            return _answered.Add(reading);
        }
    }
    [Test]
    public static void Issue2701_CueLookupDoesNotSubmitShorterReadings()
    {
        var converter = new LateKamiConverter();
        var session = new TestSession(() => new Meltype.Config.Settings { LiveConversion = true }, converter, new CompositionServices { ContextRules = ContextRules.Load(null) }, lateResults: true);
        SessionFacadeTests.Type(session, "kamihaPDFwoinnsatusur");
        converter.Requests.Clear();
        SessionFacadeTests.Type(session, "u");
        Assert.True(converter.Requests.Contains("をいんさつする"), "表示のための読み全体を頼む");
        Assert.True(!converter.Requests.Any(r => r.StartsWith("をい", StringComparison.Ordinal) && r.Length < "をいんさつする".Length),
            "手がかりを探すときは控えだけを見る: " + string.Join(", ", converter.Requests));
    }

    [Test]
    public static void Issue2701_CueStaysWhileTheNextAnswerIsPending()
    {
        // 後ろの区間の答えを待つ間も手がかりを残し、打つたびに前の区間が 紙 → 神 → 紙 と揺れないようにする
        var converter = new LateKamiConverter();
        var session = new TestSession(() => new Meltype.Config.Settings { LiveConversion = true }, converter, new CompositionServices { ContextRules = ContextRules.Load(null) }, lateResults: true);
        var shown = new List<string>();
        void Record(string? text) { if (text?.Contains("PDF") == true && (shown.Count == 0 || shown[^1] != text[..1])) shown.Add(text[..1]); }
        void Answer() { while (converter.Deliver()) Record(session.RefreshConversion()?.View?.Text); }
        foreach (var c in "kamihaPDFwoinnsatusurutokini")
        {
            Record(SessionFacadeTests.Type(session, c.ToString())[^1].View?.Text);
            Answer();
        }
        Assert.Equal("神 紙", string.Join(" ", shown), "印刷 と分かったときに 1 回だけ変わる");
        // 手がかりを消したら、残さずに変換エンジンの答えに戻す
        for (var i = 0; i < "いんさつするときに".Length; i++)
        {
            Record(session.HandleKey(VirtualKeys.Back, null, false, false, false, false).View?.Text);
            Answer();
        }
        Assert.Equal("神 紙 神", string.Join(" ", shown), "印刷 を消したら戻る");
    }
    /// <summary>さいき を 再起 にする変換エンジン (issue #1681)。</summary>
    private sealed class SaikiConverter : TestConverter
    {
        public override string? Convert(string hiragana, string? before) => hiragana == "さいき" ? "再起" : null;

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) =>
            hiragana == "さいき" ? [new("さいき", "再起")] : null;
    }
    [Test]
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
    [Test]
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
            // 子音の後ろを打ってからの っ は、今までどおり 1 音ずつ消す
            ("kitte\b\b\n", "き"),
            ("kitte\b\n", "きっ"),
        })
        {
            var k = new Keyboard();
            k.Type(keys);
            Assert.Equal(expected, k.Host.Document, keys.Replace("\b", "⌫").Replace("\n", "⏎"));
        }
    }
    [Test]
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
    [Test]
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
    [Test]
    public static void Issue1737_ShiftArrowResizesSelectedAlternative()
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
    [Test]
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
    [Test]
    public static void Issue1737_SpaceAfterF6ConvertsEverythingAsJapanese()
    {
        // F6 でかなにして見せた入力は、Space でも英語の区間に戻さず、すべてローマ字として読んで変換する
        var k = new Keyboard();
        k.Type("kyouhaMake");
        k.Press(VirtualKeys.F6);
        k.Type(" ");
        Assert.Equal("今日は|負け", string.Join("|", k.Host.View!.Clauses!));

        var j = new Keyboard();
        j.Type("botto");
        j.Press(VirtualKeys.F6);
        j.Type(" \n");
        Assert.Equal("ぼっと", j.Host.Output.Single());

        // F6 を押さなければ、今までどおり英語の区間は英語のまま
        var auto = new Keyboard();
        auto.Type("kyouhaMake");
        auto.Press(VirtualKeys.Right);
        Assert.Equal("今日は|Make", string.Join("|", auto.Host.View!.Clauses!));
    }
    /// <summary>Zenzai を使える変換エンジンの代わり。Zenzai にも頼む依頼と頼まない依頼 (<see cref="ConversionRequest.Zenzai"/>) の読みを記録する。</summary>
    private sealed class RecordingStandaloneConverter : IKanjiConverter
    {
        private readonly FakeConverter _inner = new();
        public List<string> WithZenzai { get; } = [];
        public List<string> WithoutZenzai { get; } = [];

        public IReadOnlyList<ConversionClause>? Convert(ConversionRequest request)
        {
            (request.Zenzai ? WithZenzai : WithoutZenzai).Add(request.Hiragana);
            return _inner.Convert(request);
        }

        // 控えを見るだけの問い合わせは、頼んだ読みに数えない
        public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request) => _inner.Cached(request);
    }
    [Test]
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
    [Test]
    public static void Issue1737_NoKanaAlternativeWithUnreadableLetters()
    {
        // ローマ字として読めない英字が残る読み (google → ごおgぇ) は日本語の案にならないので、すべてかなの案は出さない
        var k = new Keyboard();
        k.Type("kyouhagooglede ");
        Assert.True(!k.Host.View!.Candidates.Any(c => c.Contains("ごお", StringComparison.Ordinal)), string.Join(" ", k.Host.View.Candidates));
    }
    [Test]
    public static void Issue1737_F7OnWholeSentenceCommitsKatakana()
    {
        // 文全体の文節で F7 を押すと、変換をやめて入力全体をカタカナにする (文節に分けずに確定する)
        var k = new Keyboard();
        k.Type("botto ");
        Assert.Equal("botと", string.Join("|", k.Host.View!.Clauses!));
        k.Press(VirtualKeys.F7);
        k.Type("\n");
        Assert.Equal("ボット", k.Host.Output.Single());
    }
    [Test]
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
    [Test]
    public static void Issue1899_TechnicalWordBeforeSuru_StaysEnglish()
    {
        // #1899: share は しゃれ とも読めるが、しゃれする・まけします は日本語として成り立たない。
        // 技術用語の綴りのすぐ後ろが する の活用なら、その区間は英単語として読む (文頭でも同じ)。
        AssertCommitted(
            ("fairusharesite", "ふぁいるshareして"),
            ("fairuwosharesite", "ふぁいるをshareして"),
            ("fairushareshite", "ふぁいるshareして"),
            ("fairusharesuru", "ふぁいるshareする"),
            ("fairushareshita", "ふぁいるshareした"),
            ("koresharesite", "これshareして"),
            ("kyounosharesite", "きょうのshareして"),
            ("mainnisharesite", "mainにshareして"),
            // share 以外の技術用語も同じ (make は まけ とも読める)
            ("fairumakeshite", "ふぁいるmakeして"),
            ("koremakeshimasu", "これmakeします"),
            ("korecaseshimasu", "これcaseします"),
            // おしゃれ・おまけ は 1 語の日本語として読む (お + share / お + make に割らない)
            ("osharesuru", "おしゃれする"),
            ("oshareshite", "おしゃれして"),
            ("omakesuru", "おまけする"),
            ("omakeshite", "おまけして"),
            // 4 文字以上という条件は無い (uri・sha も技術用語なら英語)
            ("koreurisuru", "これuriする"),
            ("koreurishite", "これuriして"),
            ("koreshasuru", "これshaする"),
            ("koreshashite", "これshaして"),
            // ごとする は日本語として成り立つので、goto は日本語のまま
            ("koregotosuru", "これごとする"),
            // 日本語由来の語 (ninja) は日本語の読みのまま
            ("ninjashite", "にんじゃして"),
            ("ninjasuru", "にんじゃする"),
            // 逆向き: する が続かない share 単体は今までどおり日本語 (しゃれ)
            ("share", "しゃれ"),
            // 文頭でも、する の活用が続けば英語
            ("sharesuru", "shareする"),
            ("sharesite", "shareして"),
            ("shareshitara", "shareしたら"),
            // する の活用は しない・します なども同じ
            ("shareshinai", "shareしない"),
            ("shareshimasu", "shareします"),
            ("shareshiteiru", "shareしている"),
            ("sharesareru", "shareされる"),
            ("sharesarenai", "shareされない"),
            ("makeshite", "makeして"),
            // させ は一段動詞の使役形 (負けさせた・褒めさせて) とも読む。読みが一段動詞の語幹なら日本語のまま
            ("wazatomakesaseta", "わざとまけさせた"),
            ("wazatomakesaserareta", "わざとまけさせられた"),
            ("aitewomakesasenaiyounisuru", "あいてをまけさせないようにする"),
            ("mottohomesasete", "もっとほめさせて"),
            ("homesaseru", "ほめさせる"),
            ("sharesaseru", "しゃれさせる"),
            ("sharesaseta", "しゃれさせた"),
            // され・せず は一段動詞の使役形ではないので、する の活用として英語のまま
            ("makesareta", "makeされた"),
            ("makesezu", "makeせず"),
            // させず は使役形なので、一段動詞の語幹なら日本語のまま
            ("makesasezu", "まけさせず"),
            ("wazatomakesasezu", "わざとまけさせず"),
            // 一段動詞の語幹でない技術用語は させ でも英語
            ("casesaseru", "caseさせる"),
            ("casesasezu", "caseさせず"),
            ("urisaseru", "uriさせる"),
            // 技術用語でない英単語 (memo・site) と付属語 (ため・ので) は今までどおり日本語
            ("memoshite", "めもして"),
            ("korememoshite", "これめもして"),
            ("fairumemoshite", "ふぁいるめもして"),
            ("tameshite", "ためして"),
            ("korewotameshite", "これをためして"),
            ("sounanodeshite", "そうなのでして"),
            ("korekarasiteshite", "これからしてして"));
    }
    [Test]
    public static void Issue958_SpaceAroundNumbers()
    {
        // #958: 設定「半角数字の前後に半角スペース」。英単語の設定とは別に切り替える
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
    [Test]
    public static void Issue455_OemNoPasokon()
    {
        // Issue #455: oem は 3 文字の略語。oemnopasokonn を おえもの と読まず、oem + の + ぱそこん。
        // 漢字変換のないランナーでは、打った小文字のまま oemのぱそこん。おえむ (oemu) は日本語のまま。
        var k = new Keyboard();
        k.Type("oemnopasokonn\n");
        Assert.Equal("oemのぱそこん", k.Host.Document);
        k = new Keyboard();
        k.Type("oemu\n");
        Assert.Equal("おえむ", k.Host.Document);
    }
    [Test]
    public static void Issue407_TsuideNiFetch()
    {
        // Issue #407: ついでに の途中の ide を英単語にしない。見出しが先頭の ideにfetch は英字のまま。
        AssertCommitted(
            ("tuidenifetch upstream", "ついでにfetch upstream"),
            ("idenifetch", "ideにfetch"));
    }
    [Test]
    public static void Issue338_ZArrowKeys()
    {
        // Issue #338: zh / zj / zk / zl は Microsoft IME と同じ矢印。z + 記号は今までどおり。zz の次の l (puzzle) は矢印にしない。
        AssertCommitted(
            ("zh", "←"), ("zj", "↓"), ("zk", "↑"), ("zl", "→"),
            ("z/", "・"), ("zu", "ず"), ("puzzle", "puzzle"));
    }
    [Test]
    public static void Issue2013_ZArrowAfterKanaIsNotTypo()
    {
        // Issue #2013: かなの後ろの zl (→) を、確定のときに前のローマ字と合わせて打ち間違い (hogezo) として ぞ に直さない。
        // z + 母音 (hogezo) は今までどおり ぞ。
        AssertCommitted(
            ("hogezl", "ほげ→"), ("hogezlfuga", "ほげ→ふが"), ("hogezk", "ほげ↑"), ("truezlfalse", "true→false"),
            ("hogezo", "ほげぞ"));
    }
    [Test]
    public static void Issue2704_UpperZIsLetter()
    {
        // Issue #2704: Shift で打った大文字の Z は英字。Z + hjkl・記号を矢印・記号にしない (Zjiku → Zじく)。小文字の z は今までどおり
        AssertCommitted(
            ("Zjiku", "Zじく"), ("Zh", "Zh"), ("Z.", "Z."),
            ("zj", "↓"), ("z.", "…"));
    }
    [Test]
    public static void Issue1008_ZSymbolsCanBeTurnedOff()
    {
        // Issue #1008: 設定「z + 記号・hjkl で記号・矢印を入れる」を OFF にすると、z はほかの英字と同じ (1000Hz. の z. を … にしない)
        foreach (var (typed, expected) in new[] { ("z.", "z."), ("zh", "zh"), ("zkai", "zかい"), ("zu", "ず") })
        {
            var k = new Keyboard { ZSymbols = false };
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, typed);
        }
        var on = new Keyboard();
        on.Type("z.\n");
        Assert.Equal("…", on.Host.Document, "既定 (ON) は今までどおり");
    }
    [Test]
    public static void Issue989_NumberKeysCommitConversion()
    {
        // #989: 設定を OFF にすると、変換中の上の段の数字は、今の候補で確定してから数字を入力する (zu Space 1 → 図1)
        var off = new Keyboard { NumberKeysSelectCandidates = false };
        off.Type("kyouha ");
        Assert.True(off.Host.View is { Converting: true }, "変換中");
        off.Type("10\n");
        Assert.Equal("今日は10", off.Host.Document);
        // 既定 (ON) は今までどおり番号で選ぶ (数字は入らない)
        var on = new Keyboard();
        on.Type("kyouha ");
        on.Type("1");
        Assert.True(!on.Host.Document.Contains('1'), "番号で選ぶ: " + on.Host.Document);
    }
    [Test]
    public static void Issue885_SuitYoku()
    {
        // Issue #885: suit は英単語だが、t + yo を ちょ と読むと すいちょく (垂直) になるので、全体を日本語にする。
        // 英単語の後ろの助詞 (githubya → githubや) と、日本語の読みにならない英単語 + yo (editよ) は今までどおり英字を残す。
        AssertCommitted(
            ("suityoku", "すいちょく"),
            ("githubya", "GitHubや"),
            ("edityo", "editよ"));
        var text = new Composition.CompositionTextState();
        var env = TestSupport.Env(Detector);
        foreach (var c in "suityoku") text = CompositionText.Append(text, c);
        Assert.Equal("JA:suityoku", string.Join(" | ", CompositionText.Segments(CompositionText.Read(text, env), env).Select(s => (s.IsEnglish ? "EN:" : "JA:") + s.Raw)));
    }
    [Test]
    public static void Issue1945_DirectModeLogHidesTypedKeyUnlessRecordTextIsOn()
    {
        // 英数状態の判定を数字で打ち切ったログに、打った数字のキーコード (kana1 の 1 で 0x31) が設定に関係なく残っていた。
        var recordText = Meltype.Diagnostics.Log.RecordText;
        try
        {
            // 数字のほか、記号 (, は 0xBC)  で打ち切ったときも同じ。
            // 逆向き: OFF でもログ自体は残し (判定を打ち切ったことは調べるときに要る)、ON ならキーを残す。
            foreach (var (keys, code) in new[] { ("kana1", "0x31"), ("kana,", "0xBC") })
            {
                foreach (var withText in new[] { false, true })
                {
                    Meltype.Diagnostics.Log.RecordText = withText;
                    var version = Meltype.Diagnostics.Log.Version;
                    new Keyboard(direct: true, directAutoDetect: true).Type(keys);
                    var logged = Meltype.Diagnostics.Log.Snapshot().TakeLast((int)Math.Min(Meltype.Diagnostics.Log.Version - version, 1000)).Select(e => e.Message).ToList();
                    var entry = logged.LastOrDefault(m => m.StartsWith("英数状態の判定を打ち切り", StringComparison.Ordinal));
                    Assert.True(entry is not null, $"{keys}: 設定に関係なく打ち切りのログは残す");
                    Assert.Equal(withText, entry!.Contains(code), $"{keys}: 打ったキーは設定どおり: " + entry);
                    // OFF なら、この打鍵で出たどのログにも打った英字が出ない
                    if (!withText) Assert.True(!logged.Any(m => m.Contains("kana")), $"{keys}: 打った英字を残さない: " + string.Join(" / ", logged));
                }
            }
        }
        finally
        {
            Meltype.Diagnostics.Log.RecordText = recordText;
        }
    }
    [Test]
    public static void Issue1644_CommitLogsSegmentReason()
    {
        // 確定のたびに、区切りの重みと次点をログに残す。既定では打った文字を出さず、区間の言語と文字数だけ
        var recordText = Meltype.Diagnostics.Log.RecordText;
        try
        {
            foreach (var withText in new[] { false, true })
            {
                Meltype.Diagnostics.Log.RecordText = withText;
                var entry = CommitLog(new Keyboard(), "kyouhagoogle\n");
                Assert.True(entry.Contains("区切り ") && entry.Contains("次点 "), "区切りと次点: " + entry);
                Assert.Equal(withText, entry.Contains("google"), "打った文字は設定どおり: " + entry);
                if (!withText) Assert.True(entry.Contains("EN(6)"), "文字の代わりに文字数: " + entry);
            }

            // 保護区間を含む入力も、保護区間以外の区切りの重みを出す
            var text = new Composition.CompositionTextState();
            var env = TestSupport.Env(Detector);
            foreach (var c in "@kuraido kyouha") text = CompositionText.Append(text, c);
            var mention = CompositionText.ExplainSegments(CompositionText.Read(text, env), env);
            Assert.True(mention.Contains("保護区間") && mention.Contains("区切り "), "保護区間と、ほかの区間の区切り: " + mention);
        }
        finally
        {
            Meltype.Diagnostics.Log.RecordText = recordText;
        }

        static string CommitLog(Keyboard k, string keys)
        {
            k.Type(keys);
            return Meltype.Diagnostics.Log.Snapshot().Last(e => e.Level == Meltype.Diagnostics.LogLevel.Decision && e.Message.StartsWith("確定:", StringComparison.Ordinal)).Message;
        }
    }
}
