// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Conversion;
using Meltype.Conversion.Engines;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;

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
    public static void Issue303_ArtistNames_StayEnglish()
    {
        // Issue #303: 大文字の語 + 日本語 (K|はぃふぁ、She|えらん、Gran|で) に区切られていた名前と、記号を混ぜて書く名前
        TypingHarness.AssertCommitted(
            ("Wiz Khalifa", "Wiz Khalifa"), ("Ariana Grande", "Ariana Grande"), ("Ed Sheeran", "Ed Sheeran"),
            ("Marshmello", "Marshmello"), ("beabadoobee", "beabadoobee"), ("The Chainsmokers", "The Chainsmokers"),
            ("999dobby", "999dobby"),
            ("B.o.B", "B.o.B"), ("U.S.A.", "U.S.A."), ("Chri$tian Gate$", "Chri$tian Gate$"), ("Ke$ha", "Ke$ha"),
            // 大文字の語 + 助詞は今までどおり区切る
            ("Anisiyouka", "Aにしようか"), ("Tokyonisumu", "Tokyoにすむ"));
    }

    [Fact]
    public static void Issue369_Huihui_StaysEnglish()
    {
        // Issue #369: huihui (AI のモデルを出している huihui-ai) が ふいふい (→ 回回) になっていた。ふいふい は日本語の語ではない
        TypingHarness.AssertCommitted(("huihui", "huihui"), ("huihuino", "huihuiの"), ("fuifui", "ふいふい"));
    }

    [Fact]
    public static void Issue413_VibeCodingStaysEnglish()
    {
        // vibe も coding もローマ字として途中まで読める (ゔぃべ、こぢん + g)。2 語の合成語なので英語のまま。
        TypingHarness.AssertCommitted(("vibecoding", "vibecoding"), ("vibecodingga", "vibecodingが"));
    }

    [Fact]
    public static void Issue377_EnglishCompound_StaysEnglish()
    {
        // Issue #377: gameover が がめover になっていた (game は がめ と読める)。英単語 2 つの合成語で、後ろの語 (over) が
        // ローマ字として最後まで読めないなら、前の語も英語。よく使う日本語の語 (sake・made) の後ろは今までどおり
        TypingHarness.AssertCommitted(
            ("gameover", "gameover"), ("gameoverninaru", "gameoverになる"),
            ("sakeover", "さけover"), ("madeover", "までover"), ("shabushabu", "しゃぶしゃぶ"), ("commitshitai", "commitしたい"));
    }

    [Fact]
    public static void Issue351_CapitalLetterThenJapaneseWord_IsSplit()
    {
        // Issue #351: やばいTシャツ屋さん (yabaiTshatuyasann) が やばいTshatuyasann になっていた。
        // 大文字の子音 1 文字 + よく使う日本語の語 (しゃつ) で、合わせると頭から読めない (tsh) なら、大文字 1 文字 + 日本語
        foreach (var (typed, expected) in new[]
        {
            ("yabaiTshatuyasann", "やばいTしゃつやさん"), ("yabaiTshatsuyasan", "やばいTしゃつやさん"), ("Tshatsuwokau", "Tしゃつをかう"),
            // 名前・英単語は今までどおり
            ("Tanaka", "Tanaka"), ("Grape", "Grape"), ("Spike", "Spike"), ("Krita", "Krita"), ("Snake", "Snake"),
        })
        {
            // Spike は S + ぴけ とも読めるので、よく使う英単語の一覧にあるから英語
            var k = new TypingHarness.Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, typed);
        }
    }

    [Fact]
    public static void Issue1744_CapitalizedJapaneseName_IsNotSplit()
    {
        // Issue #1744・#2168: 大文字で始めて打った日本人名が、頭で切られて日本語が続いていた (T赤橋・Yukiしろ・Takeもと・Toyoだ・Satoし)。
        TypingHarness.AssertCommitted(
            ("Takahashi", "Takahashi"), ("Yukishiro", "Yukishiro"), ("Takemoto", "Takemoto"), ("Toyoda", "Toyoda"), ("Satoshi", "Satoshi"),
            // 長音を書かないヘボン式と、書いた綴り
            ("Sato", "Sato"), ("Satou", "Satou"),
            // 名前の後ろの付属語は日本語のまま。小文字で打った名前は日本語
            ("Tanakaga", "Tanakaが"), ("Satoshiha", "Satoshiは"), ("takahashi", "たかはし"));
    }

    [Fact]
    public static void Issue1907_BrandSpelledLikeJapaneseWord_IsEnglishInItsCasing()
    {
        // Issue #1907: brands.txt の Zenzai を大文字で打っても、知らない語として Zen|ざい に割っていた
        TypingHarness.AssertCommitted(
            ("Zenzai", "Zenzai"), ("Karukan", "Karukan"), ("Zenzaiwotukau", "Zenzaiをつかう"),
            // 小文字で打った同じ綴りは日本語の語
            ("zenzai", "ぜんざい"), ("karukan", "かるかん"));
    }

    [Fact]
    public static void BrandSpelling_IsEnglishInLowercase()
    {
        // brands.txt の綴りを大文字・小文字まで同じときだけ英単語にしていたので、小文字の vrchatwo を vrc|は|two に割っていた
        TypingHarness.AssertCommitted(("vrchatwo", "VRChatを"), ("VRChatwo", "VRChatを"), ("ime", "ime"), ("IMEde", "IMEで"));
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
    public static void Issue376_SuruAfterEnglishAndParticle_IsJapanese()
    {
        // Issue #376: 英単語 + 助詞 + する の活用 (password|ni|site) を、英単語 + 助詞 + 英単語 (api|no|error) と見て site を英字にしていた
        TypingHarness.AssertCommitted(
            ("passwordnisite", "passwordにして"), ("passwordwosite", "passwordをして"), ("passwordnisitekudasai", "passwordにしてください"),
            ("emailwositai", "emailをしたい"),
            // 英単語 + 助詞 + 英単語 は今までどおり
            ("apinoerror", "apiのerror"), ("websitewomiru", "websiteをみる"));
    }

    [Fact]
    public static void Issue379_CSpelledEnglishWordThenParticle_StaysEnglish()
    {
        // Issue #379: face の後に日本語 (face + ni) が ふぁせに (ファ背に) になっていた。c で綴った英単語 + 助詞 は英単語 + 助詞。
        // 日本語の途中の c 行の綴り (fucarete・shoucanshi) は今までどおり日本語
        TypingHarness.AssertCommitted(
            ("faceni", "faceに"), ("facewo", "faceを"), ("faceniutsu", "faceにうつ"), ("placega", "placeが"),
            ("fucarete", "ふかれて"), ("shoucanshi", "しょうかんし"));
    }

    [Fact]
    public static void Issue357_Delegate_StaysEnglish()
    {
        // Issue #357: handanwodelegatesuru が 判断をでlegateする (de|legate) になっていた。今の main では delegate のまま (戻らないように)
        TypingHarness.AssertCommitted(("handanwodelegatesuru", "はんだんをdelegateする"), ("delegate", "delegate"), ("delegatewotsukau", "delegateをつかう"));
    }

    [Fact]
    public static void Issue1873_PluralOfKnownWord_StaysEnglish()
    {
        // Issue #1873: english-words.txt は deploy を持たず ploys を持つので、deploys が de|ploys に割れていた
        TypingHarness.AssertCommitted(
            ("deploys", "deploys"), ("updates", "updates"),
            // 逆向き: 英単語の後ろの す で始まる日本語はそのまま
            ("deploysuru", "deployする"), ("reflectsareta", "reflectされた"));
    }

    [Fact]
    public static void Issue378_Memoirs_StaysEnglish()
    {
        // Issue #378: memoirs が メモリ絵s になる報告。今の main では memoirs・memories とも英字のまま (戻らないように)
        TypingHarness.AssertCommitted(("memoirs", "memoirs"), ("memories", "memories"), ("memoirsgaii", "memoirsがいい"));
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
    public static void Issue594_Shatsu_KeepsJapaneseReadingWithEnglishPrefix()
    {
        // shat は英単語でも、しゃつ の tsu を t + su に分けない。
        TypingHarness.AssertCommitted(
            ("shatsu", "しゃつ"), ("shatu", "しゃつ"), ("syatsu", "しゃつ"), ("syatu", "しゃつ"),
            ("shatsuwokau", "しゃつをかう"), ("Tshatsu", "Tしゃつ"),
            ("I shat", "I shat"),
            ("commitsuru", "commitする"), ("commitsite", "commitして"), ("reflectsareta", "reflectされた"),
            ("shutsita", "shutした"), ("shitsumon", "しつもん"), ("teishutsushita", "ていしゅつした"),
            ("sounitsuite", "そうについて"), ("AInitsuite", "AIについて"));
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
    public static void Laughter_IsNotTakenAsWordFoundMidRomaji()
    {
        // kiyagat|taw の taw (ビー玉) で、笑いの w を英字にしていた (きやがっtaw)
        TypingHarness.AssertCommitted(("kiyagattaw", "きやがったw"), ("kitaw!", "きたw！"), ("new", "new"), ("show", "show"));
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

    [Fact]
    public static void EnglishSentences()
    {
        foreach (var sentence in new[] { "I want to go to the park", "make sure you have time", "the meeting is at nine", "my name is taro", "this is a pen" })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(sentence + "\n");
            Assert.Equal(sentence, k.Host.Document, "英文");
        }
    }

    [Fact]
    public static void JapaneseSentences()
    {
        foreach (var (typed, expected) in new[]
        {
            ("kore ha pen desu", "これはぺんです"),
            ("GitHub no repo", "GitHub のrepo"),
            ("Google to Apple", "Google とApple"),
            ("watashi ha sushi ga suki", "わたしはすしがすき"),
            ("mala", "まぁ"),
        })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, "日本語の文");
        }
    }
}

public static class KanaInputTests
{
    private static TypingHarness.Keyboard Kana(bool manual = false) => new() { Kana = true, Manual = manual };

    [Fact]
    public static void KanaKeys_ProduceKana()
    {
        var k = Kana();
        k.TypeKanaKeys("tu");
        Assert.Equal("かな", k.Showing, "T = か, U = な");
        k.TypeKanaKeys("t@");
        Assert.Equal("かなが", k.Showing, "濁点は直前のかなに付く");
        k.Press(VirtualKeys.Back);
        Assert.Equal("かな", k.Showing, "BackSpace で が を 1 文字消す");
    }

    [Fact]
    public static void KanaKeys_ShiftGivesSmallKanaAndPunctuation()
    {
        var k = Kana();
        k.TypeKeys((0x45, true), (0x5A, true), (0xBC, true), (0xBE, true), (0x33, false), (0x33, true));
        Assert.Equal("ぃっ、。あぁ", k.Showing);
        k.TypeKeys((0xBC, false));
        Assert.Equal("ぃっ、。あぁね", k.Showing, "Shift なしの , は ね");
    }

    [Fact]
    public static void KanaInput_EnglishWordsAreShownAsEnglish()
    {
        var k = Kana();
        k.TypeKanaKeys("google");
        Assert.Equal("google", k.Showing, "打ったキーが英単語で、かなとしては日本語にならない");
        k.Type("\n");
        Assert.Equal("google", k.Host.Document);

        var japanese = Kana();
        japanese.TypeKanaKeys("byiaf");
        Assert.Equal("こんにちは", japanese.Showing);
    }

    [Fact]
    public static void KanaInput_ShiftOverlappingAKey_StaysKana()
    {
        // #135: にゅうりょく の ゅ (Shift+8) を打つ Shift が、前後のキー (に = I) に重なると、Shift+I が英字の I として残っていた (Iゅ雨力)。
        // かな入力で、Shift を押した英字 1 文字の後ろにかなが続くなら、かなの打ち間違い (Shift の押しすぎ)
        foreach (var keys in new[]
        {
            new[] { (0x49, true), (0x38, true), (0x34, false), (0x4C, false), (0x39, true), (0x48, false) },  // Shift+I ゅ う り ょ く
            new[] { (0x49, false), (0x38, true), (0x34, false), (0x4C, true), (0x39, true), (0x48, false) }, // に ゅ う Shift+L ょ く
        })
        {
            var k = Kana();
            k.TypeKeys(keys);
            Assert.Equal("にゅうりょく", k.Showing, string.Join(" ", keys.Select(x => (x.Item2 ? "Shift+" : "") + (char)x.Item1)));
        }
        // 大文字で始まる英単語 (Google) は今までどおり英字
        var word = Kana();
        word.TypeKeys((0x47, true), (0x4F, false), (0x4F, false), (0x47, false), (0x4C, false), (0x45, false));
        Assert.Equal("Google", word.Showing);
    }

    [Fact]
    public static void KanaInput_Punctuation_FollowsSetting()
    {
        // かな入力の 、 (Shift+ね) と 。 (Shift+る) も句読点の設定に合わせる
        var k = Kana();
        k.Punctuation = PunctuationStyle.FullWidthCommaPeriod;
        k.TypeKeys(KanaQualityTests.KeysFor("はい、はい。"));
        k.Type("\n");
        Assert.Equal("はい，はい．", k.Host.Document);
    }

    [Fact]
    public static void KanaInput_SpaceAroundEnglish()
    {
        // かな入力でも、確定した英単語の前後に半角スペースが入る
        var k = Kana();
        k.SpaceAroundEnglish = true;
        k.TypeKanaKeys("google");
        k.Type("\n");
        k.TypeKanaKeys("byiaf");
        k.Type("\n");
        Assert.Equal("google こんにちは", k.Host.Document);
    }

    [Fact]
    public static void KanaInput_ShiftSmallKana_IsNotCapitalLetter()
    {
        // っ (Shift+Z)・ぃ (Shift+E) は、大文字で打った英語ではない (たのしかった が たのしかZq になっていた)
        var k = Kana();
        k.TypeKeys(KanaQualityTests.KeysFor("たのしかった"));
        k.Type("\n");
        Assert.Equal("たのしかった", k.Host.Document);
    }

    [Fact]
    public static void KanaInput_EnglishAfterJapanese()
    {
        // 日本語のすぐ後ろの英単語も英字にする (きょうは + google が きららきりい になっていた)
        var k = Kana();
        k.TypeKeys(KanaQualityTests.KeysFor("きょうは"));
        k.TypeKanaKeys("google");
        k.TypeKeys(KanaQualityTests.KeysFor("でけんさく"));
        k.Type("\n");
        Assert.Equal("きょうはgoogleでけんさく", k.Host.Document);

        var after = Kana();
        after.Host.PrecedingText = "今日は";
        after.TypeKanaKeys("google");
        after.Type("\n");
        Assert.Equal("google", after.Host.Document, "確定済みの日本語の後ろ");
    }

    [Fact]
    public static void KanaInput_FollowsManual()
    {
        var manual = Kana(manual: true);
        manual.TypeKanaKeys("google");
        Assert.Equal("きららきりい", manual.Showing, "手動: 自動では英字にしない");
        Assert.True(manual.Host.View!.Hint.Contains("Tab → google"), manual.Host.View.Hint);

        var shift = Kana(manual: true);
        shift.TypeKanaKeys("Google");
        Assert.Equal("Google", shift.Showing, "Shift で打った大文字始まりは英語");
    }
}

public static class MisspellingTests
{
    [Fact]
    public static void Misspelling_IsSuggestedAndFixedWithTab()
    {
        var k = new TypingHarness.Keyboard();
        k.Type("buresureddo");
        Assert.Equal("ぶれすれっど", k.Showing);
        Assert.Equal("もしかして: ブレスレット　<Tab>で修正", k.Host.View!.Suggestion, "変換ボックスの「もしかして」の行");
        Assert.True(!k.Host.View.Hint.Contains("もしかして"), "案内の行には出さない");
        k.Press(VirtualKeys.Tab);
        Assert.Equal("ぶれすれっと", k.Showing, "Tab で正しい読みに直す");
        Assert.True(!k.Host.View!.Hint.Contains("もしかして"), "直した後は出ない");
        k.Type("\n");
        Assert.Equal("ぶれすれっと", k.Host.Document);
    }

    [Fact]
    public static void Misspelling_ListedPairsAndSpellingVariants()
    {
        foreach (var (typed, right) in new[]
        {
            ("shumire-shon", "シミュレーション"),
            ("komyunike-shon", null),
            ("kominyuke-shon", "コミュニケーション"),
            ("bure-suretto", "ブレスレット"),
            ("figiasuke-to", "フィギュア"),
            ("kyouhaiitenki", null),
            ("buresurettowokau", null),
        })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed);
            var suggestion = k.Host.View!.Suggestion ?? "";
            if (right is null) Assert.True(suggestion.Length == 0, $"{typed}: 誤りではない ({suggestion})");
            else Assert.True(suggestion.Contains($"もしかして: {right}"), $"{typed}: {suggestion}");
        }
    }

    [Fact]
    public static void Misspelling_TabWhileConverting_Reconverts()
    {
        var k = new TypingHarness.Keyboard();
        k.Type("buresureddo ");
        Assert.True(k.Host.View!.Converting, "Space で変換中");
        Assert.True(k.Host.View.Suggestion?.Contains("もしかして: ブレスレット") == true, k.Host.View.Suggestion ?? "");
        k.Press(VirtualKeys.Tab);
        Assert.True(k.Host.View!.Converting, "直して変換し直す");
        Assert.Equal("ぶれすれっと", k.Showing);
    }
}

public static class CodeProfileTests
{
    [Fact]
    public static void LineContext_MultiLineStringsAndComments()
    {
        var settings = new Settings();
        // Python の """ の中の行 (本文) で日本語が打てなかった
        Assert.Equal(LineKind.String, LineContext.ClassifyText("def f():\n    \"\"\"\n    ", settings));
        Assert.Equal(LineKind.String, LineContext.ClassifyText("x = '''\nほん", settings));
        Assert.Equal(LineKind.Comment, LineContext.ClassifyText("/*\n  説明", settings));
        Assert.Equal(LineKind.Comment, LineContext.ClassifyText("<!--\n", settings));
        // 閉じた後はコード
        Assert.Equal(LineKind.Code, LineContext.ClassifyText("\"\"\"\ndoc\n\"\"\"\nx = ", settings));
        Assert.Equal(LineKind.Code, LineContext.ClassifyText("/* a */\nint x = ", settings));
        // コメント・1 行の文字列の中の """ /* は数えない
        Assert.Equal(LineKind.Code, LineContext.ClassifyText("# \"\"\" in comment\nx = ", settings));
        Assert.Equal(LineKind.Code, LineContext.ClassifyText("s = \"/*\"\nx = ", settings));
    }

    [Fact]
    public static void LineContext_HashBoundariesAcrossLines()
    {
        var settings = new Settings();
        foreach (var terminal in new[] { false, true })
            foreach (var newline in new[] { "\n", "\r\n" })
            {
                // 指令の見出し・診断文にある記号は、次の行のコメント・文字列を開かない。
                foreach (var before in new[] { "#region /*", "#error \"\"\"", "#warning '''", "/* 説明 */ #region /*" })
                    Assert.Equal(LineKind.Code, LineContext.ClassifyText(before + newline + "int x = ", settings, terminal), before);
                Assert.Equal(LineKind.Comment, LineContext.ClassifyText("#define NAME /* 説明" + newline, settings, terminal));
                Assert.Equal(LineKind.Comment, LineContext.ClassifyText("#foo<!--" + newline, settings, terminal));
                Assert.Equal(LineKind.Comment, LineContext.ClassifyText("echo `cmd #region ` /* 説明" + newline + "next", settings, terminal));
                Assert.Equal(LineKind.Code, LineContext.ClassifyText("/* 前の行" + newline + " */ #region 見出し", settings, terminal));
                // 前の行のコメントを閉じた後の #region は行頭の指令ではないので、後ろの /* がコメントを開く。
                Assert.Equal(LineKind.Comment, LineContext.ClassifyText("/* 前の行" + newline + " */ #region /* 説明" + newline, settings, terminal));
                Assert.Equal(LineKind.Code, LineContext.ClassifyText("/* outer" + newline + "/* text */ #region ", settings, terminal));
                Assert.Equal(LineKind.Comment, LineContext.ClassifyText("/* outer" + newline + "/* text */ #region /* open" + newline + "next", settings, terminal));
                // 今の行の /* はコメントでも、実行済みのコマンドから次のプロンプトへは持ち越さない。
                if (terminal)
                {
                    Assert.Equal(LineKind.Comment, LineContext.ClassifyText("echo $# /* 説明", settings, terminal));
                    Assert.Equal(LineKind.Code, LineContext.ClassifyText("echo $# /* 説明" + newline + "$ ", settings, terminal));
                }
            }
    }

    [Fact]
    public static void Settings_CodeAppsAreCode()
    {
        var settings = new Settings();
        Assert.Equal(AppProfile.Code, settings.ProfileFor("Code.exe"));
        Assert.Equal(AppProfile.Code, settings.ProfileFor("windowsterminal.exe"), "大文字小文字は区別しない");
        Assert.Equal(AppProfile.General, settings.ProfileFor("chrome.exe"));
        Assert.Equal(AppProfile.Code, settings.Clone().ProfileFor("Code.exe"), "複製しても種類を保つ");

        // v3 の設定ファイル (種類が無い) を読み込むと、コードエディター・ターミナルが「コード」になる。ユーザーが OFF にしたものは OFF のまま。
        var old = new Settings { SettingsVersion = 3, AppRules = [new AppRule { Process = "Code.exe", Enabled = false }, new AppRule { Process = "chrome.exe" }] };
        old.Migrate();
        Assert.Equal(AppProfile.Code, old.ProfileFor("Code.exe"));
        Assert.True(!old.IsAppEnabled("Code.exe"), "OFF のまま");
        Assert.Equal(AppProfile.Code, old.ProfileFor("pwsh.exe"), "ルールが無いコードアプリは既定のルール");
        Assert.Equal(AppProfile.General, old.ProfileFor("chrome.exe"));
    }

    [Fact]
    public static void Issue2106_DefaultAppRulesAddedAfterTheConfigWasCreated_Apply()
    {
        // #2106: v1.5.1 で既定の「コード」に足したターミナルが、v1.5.0 の config.json (既定のルールを保存していた) に入らなかった。
        // v1.5.0 の既定のルールのまま、プロファイルにも同じ一覧がある config.json
        using var directory = new TempDirectory();
        const string rules = """[{ "Process": "Code.exe", "Enabled": true, "Profile": "Code" }, { "Process": "mstsc.exe", "Enabled": false }, { "Process": "line.exe", "Enabled": false }]""";
        var path = directory.Write("config.json", $$"""{ "SettingsVersion": 9, "AppRules": {{rules}}, "Profiles": [{ "Name": "標準", "Values": { "AppRules": {{rules}} } }, { "Name": "仕事", "Values": { "AppRules": {{rules}} } }] }""");
        var loaded = Settings.Load(path);
        foreach (var settings in new[] { loaded, loaded.SwitchProfile("仕事") })
        {
            foreach (var app in new[] { "com.apple.Terminal", "com.mitchellh.ghostty", "ghostty", "konsole" })
                Assert.Equal(AppProfile.Code, settings.ProfileFor(app), app);
            Assert.Equal("line.exe", string.Join(",", settings.AppRules.Select(r => r.Process)), "既定と同じルールは保存しない");
            Assert.True(!settings.IsAppEnabled("mstsc.exe") && !settings.IsAppEnabled("line.exe"));
        }
        Assert.True(!File.ReadAllText(path).Contains("Code.exe", StringComparison.Ordinal), "移行した config.json にも既定のルールを書かない");
    }

    [Fact]
    public static void AppRulesMigratedToV16_KeepTheLastRuleForTheSameApp()
    {
        // 同じアプリのルールは後ろを使う。後ろが既定と同じでも、前の OFF を使わない
        using var directory = new TempDirectory();
        const string rules = """[{ "Process": "Code.exe", "Enabled": false, "Profile": "Code" }, { "Process": " code.exe", "Enabled": true, "Profile": "Code" }]""";
        var path = directory.Write("config.json", $$"""{ "SettingsVersion": 15, "AppRules": {{rules}}, "Profiles": [{ "Name": "標準", "Values": { "AppRules": {{rules}} } }, { "Name": "仕事", "Values": { "AppRules": {{rules}} } }] }""");
        var loaded = Settings.Load(path);
        foreach (var settings in new[] { loaded, loaded.SwitchProfile("仕事") })
        {
            Assert.True(settings.IsAppEnabled("Code.exe"), "後ろの ON を使う");
            Assert.Equal(0, settings.AppRules.Count, "既定と同じルールだけが残ったので保存しない");
        }

        var table = new Settings().AppRulesWithDefaults();
        table.Add(new AppRule { Process = "line.exe", Enabled = false });
        table.Add(new AppRule { Process = "Line.exe" });
        table.Add(new AppRule { Process = "Code.exe", Enabled = false, Profile = AppProfile.Code });
        table.Add(new AppRule { Process = "code.exe", Profile = AppProfile.Code });
        var saved = new Settings { AppRules = Settings.AppRulesToSave(table) }.Normalize();
        Assert.True(saved.IsAppEnabled("Code.exe"), "表でも後ろの行 (既定と同じ) を使う");
        Assert.True(saved.IsAppEnabled("line.exe"), "既定に無いアプリも後ろの行を使う");
    }

    [Fact]
    public static void AppRulesEditedOnScreen_SaveOnlyChangesFromTheDefaults()
    {
        var settings = new Settings { AppRules = [new AppRule { Process = "line.exe", Enabled = false }, new AppRule { Process = "Code.exe", Enabled = false, Profile = AppProfile.Code }] };
        var table = settings.AppRulesWithDefaults();
        Assert.True(table.Any(r => r.Process == "konsole" && r.Profile == AppProfile.Code), "表には既定のルールも出す");
        Assert.True(table.Single(r => r.Process == "Code.exe") is { Enabled: false }, "既定のアプリはユーザーのルールを出す");
        Assert.True(Settings.AppRulesToSave(table).ToHashSet().SetEquals(settings.AppRules), "変えていなければ、保存するルールも変わらない");

        table.RemoveAll(r => r.Process == "konsole");
        Assert.Equal(new AppRule { Process = "konsole" }, Settings.AppRulesToSave(table).Single(r => r.Process == "konsole"), "表から消した既定のアプリは、一般・有効のルールにする");
    }

    [Fact]
    public static void AppRules_LaterRuleForTheSameApp_Wins()
    {
        // #233: 既定の一覧の Code.exe (コード) の後ろに、config.json で Enabled: false の Code.exe を足しても OFF にならなかった
        using var directory = new TempDirectory();
        var config = directory.File("config.json");
        var settings = new Settings();
        settings.AppRules.Add(new AppRule { Process = "code.exe", Enabled = false });
        settings.Save(config);
        var loaded = Settings.Load(config);
        Assert.True(!loaded.IsAppEnabled("Code.exe"), "後から足した OFF を使う");
        Assert.Equal(1, loaded.AppRules.Count(r => string.Equals(r.Process, "Code.exe", StringComparison.OrdinalIgnoreCase)), "1 つにまとめる");
        Assert.True(loaded.IsAppEnabled("pwsh.exe"), "ほかのアプリはそのまま");
    }

    [Fact]
    public static void Settings_CustomAppKinds()
    {
        // 報告: アプリ別設定の種類を、一般とコードだけでなく自分で作れるように。
        var settings = new Settings
        {
            AutoDetection = true,
            AppKinds = [new AppKind { Name = "チャット", Base = AppProfile.General, AutoDetection = false, LiveConversion = false }],
            AppRules = [new AppRule { Process = "Discord.exe", Kind = "チャット" }, new AppRule { Process = "Code.exe", Profile = AppProfile.Code }],
        };
        Assert.True(!settings.ForApp("discord.exe").AutoDetection, "独自の種類の自動判定");
        Assert.True(!settings.ForApp("Discord.exe").LiveConversion, "独自の種類のライブ変換");
        Assert.True(settings.ForApp("chrome.exe").AutoDetection, "ほかのアプリは全体の設定");
        Assert.Equal(AppProfile.Code, settings.ProfileFor("Code.exe"));

        using var directory = new TempDirectory();
        var path = directory.File("config.json");
        settings.Save(path);
        var loaded = Settings.Load(path);
        Assert.Equal("チャット", loaded.KindFor("Discord.exe")?.Name, "保存して読み込んでも種類を保つ");
        Assert.True(!loaded.Clone().ForApp("Discord.exe").AutoDetection, "複製しても保つ");
        // 消した項目 (独自の種類の「最初は英数」) が残っている config.json も読める
        File.WriteAllText(path, $"{{\"SettingsVersion\":{Settings.CurrentVersion},\"AppKinds\":[{{\"Name\":\"チャット\",\"StartInEnglish\":true}}]}}");
        Assert.Equal("チャット", Settings.Load(path).AppKinds.Single().Name, "消した項目は無視する");
    }
}

public static class LanguageLearningTests
{
    [Fact]
    public static void CommonJapanese_NeedsTwoTimesToBecomeEnglish()
    {
        // 一度 kyouha を英字で確定しただけで、ずっと kyouha朝から… になっていた。
        var lexicon = JapaneseLexicon.Load(TypingHarness.Detector.Romaji);
        Assert.True(lexicon.IsCommonJapanese("kyouha") && lexicon.IsCommonJapanese("sushi"), "よく使う日本語の読み");
        Assert.True(!lexicon.IsCommonJapanese("api") && !lexicon.IsCommonJapanese("github") && !lexicon.IsCommonJapanese("tao"), "日本語の語にならない");
        var memory = new LanguageMemory(null) { IsCommonJapanese = lexicon.IsCommonJapanese };
        memory.Remember("kyouha", english: true);
        Assert.True(memory.Get("kyouha") is null, "1 回では英語にしない");
        memory.Remember("kyouha", english: true);
        Assert.Equal(true, memory.Get("kyouha") ?? false, "2 回で英語");
        memory.Remember("api", english: true);
        Assert.Equal(true, memory.Get("api") ?? false, "ふつうの語は 1 回で英語");
    }

    [Fact]
    public static void F10_TeachesEnglish_ThenUsedInContext()
    {
        var memory = new LanguageMemory(null);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("tao");
        Assert.Equal("たお", k.Showing, "最初は日本語");
        k.Press(VirtualKeys.F10);
        k.Type("\n");
        Assert.Equal("tao", k.Host.Document);
        Assert.Equal(true, memory.Get("tao"), "F10 で英字にして確定したので覚える");

        var next = new TypingHarness.Keyboard(languages: memory);
        next.Type("taonoerror\n");
        Assert.Equal("taoのerror", next.Host.Document, "次からは文の中でも英字");
    }

    [Fact]
    public static void ReadingLattice_SplitsReportedExamples()
    {
        TypingHarness.AssertCommitted(
            ("adbyuukounisuru", "adbゆうこうにする"), // #1131
            ("dive into summer", "dive into summer"), // #1125
            ("imagenzai", "いまげんざい"), ("imagewohiraku", "imageをひらく"), // #1175
            ("pa-thisyon", "ぱーてぃしょん"), ("applenoiphonehakanaritakai", "appleのiPhoneはかなりたかい"),
            ("erroraru", "errorある"),
            // issue を いっ|すえ と読まない。っ で終わる語の後ろの す (いいっす) は日本語のまま
            ("issuearu", "issueある"), ("issueyomu", "issueよむ"), ("issuetaberu", "issueたべる"),
            ("issuyo", "いっすよ"), ("issune", "いっすね"), ("iissune", "いいっすね"), ("soussu", "そうっす"), ("ittekita", "いってきた"), ("issyoniiku", "いっしょにいく"),
            // #1148 で英語になっていた日本語
            ("intoro", "いんとろ"), ("tonegawa", "とねがわ"), ("metaboriltuku", "めたぼりっく"), ("pureriri-su", "ぷれりりーす"), ("mainkurafuto", "まいんくらふと"));
    }

    [Fact]
    public static void Issue960_Kwo_IsSmallO()
    {
        TypingHarness.AssertCommitted(("kwo", "くぉ"), ("talkwo", "talkを"), ("backwo", "backを"), ("bookwotoru", "bookをとる"));
    }

    [Fact]
    public static void Issue1015_LearnedEnglishWord_ConvertKeyOffersKanji()
    {
        var memory = new LanguageMemory(null);
        // きょう はよく使う日本語の語なので、2 回直して覚える
        memory.Remember("kyou", english: true, explicitChoice: true);
        memory.Remember("kyou", english: true, explicitChoice: true);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("kyou");
        Assert.Equal("kyou", k.Showing, "入力中は覚えた英字");
        k.Press(VirtualKeys.Convert);
        var candidates = k.Host.View!.Candidates;
        Assert.Equal("今日", candidates[0], $"変換キーの第一候補は変換エンジンの漢字: {string.Join(" ", candidates)}");
    }

    [Fact]
    public static void ShortLearnedWord_DoesNotSplitJapanese()
    {
        // 一度 go を英字で確定したら、日本語 (nihongo) が にほんgo になっていた。
        var memory = new LanguageMemory(null);
        memory.Remember("go", english: true, explicitChoice: true);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("nihongo\n");
        Assert.Equal("にほんご", k.Host.Document, "日本語のすぐ後ろでは、覚えた短い英単語を使わない");
        k = new TypingHarness.Keyboard(languages: memory);
        k.Type("go\n");
        Assert.Equal("go", k.Host.Document, "単独なら覚えたとおり英字");
    }

    [Fact]
    public static void LearnedEnglishWord_ConvertShowsEngineCandidates()
    {
        // #1137: go を英字で確定したあと、go + 変換キーの候補が ご ゴ ｺﾞ go Go GO だけで、語 碁 後 が出ない。
        var memory = new LanguageMemory(null);
        // go は英単語として見えるので、F10 は大文字・小文字を変える。英字にして確定した学習を直接入れる
        memory.Remember("go", english: true, explicitChoice: true);
        var k = new TypingHarness.Keyboard(languages: memory, moreCandidates: reading => reading == "ご" ? ["語", "碁", "後"] : []);
        k.Type("go");
        Assert.Equal("go", k.Showing, "覚えたとおり英字");
        k.Press(VirtualKeys.Convert);
        var candidates = k.Host.View!.Candidates.ToList();
        Assert.True(candidates.Contains("碁") && candidates.Contains("後"), string.Join(",", candidates));
        Assert.True(candidates.IndexOf("碁") < candidates.IndexOf("ゴ"), "変換エンジンの候補はかなより前: " + string.Join(",", candidates));
        Assert.True(candidates.IndexOf("ゴ") < candidates.IndexOf("go"), "英字の候補は日本語の候補の後ろのまま: " + string.Join(",", candidates));
    }


    [Fact]
    public static void EnglishWordEndingInNg_BeforeParticle()
    {
        // kyouhameetinggaarimasu が きょうはめえちんっがあります になっていた (meeting の g が が とつながって っが)。
        TypingHarness.AssertCommitted(
            ("meetingga", "meetingが"), ("shoppinggasuki", "shoppingがすき"), ("sanngatsu", "さんがつ"),
            ("kyouhameetinggaarimasu", "きょうはmeetingがあります"), ("kyouhameetingdesu", "きょうはmeetingです"));
    }


    [Fact]
    public static void SymbolCandidates_ShowHalfOrFullWidth()
    {
        // 変換の候補で、記号が半角か全角か分からなかった (@ と ＠)。両方あるときは右に「半角」「全角」と出す。
        var k = new TypingHarness.Keyboard { SigilWords = false };
        k.Type("@ ");
        var view = k.Host.View!;
        Assert.True(view.Converting, "変換中");
        var notes = view.Notes ?? [];
        Assert.Equal(CandidateNote.HalfWidth, notes.ElementAtOrDefault(view.Candidates.ToList().IndexOf("@")), string.Join(" ", view.Candidates));
        Assert.Equal(CandidateNote.FullWidth, notes.ElementAtOrDefault(view.Candidates.ToList().IndexOf("＠")), string.Join(" ", view.Candidates));
    }

    [Fact]
    public static void Brand_TeamsFromChiimusu()
    {
        // ちーむす でも Teams を出す (issue #47。ちーむず だけだった)
        var candidates = CandidateDictionary.Load(null);
        Assert.True(candidates.Lookup("ちーむす").Contains("Teams"), string.Join(" ", candidates.Lookup("ちーむす")));
        Assert.True(candidates.Lookup("ちーむず").Contains("Teams"), "ちーむず も今までどおり");
    }

    [Fact]
    public static void TesterNames_AreCandidates()
    {
        // 協力してくださった方々の名前を変換しやすくする (issue #156)
        var candidates = CandidateDictionary.Load(null);
        foreach (var (reading, name) in new[] { ("くらいど", "くらいど！"), ("ことね", "琴音"), ("ことねりんく", "琴音Link"), ("れい", "Ray") })
            Assert.True(candidates.Lookup(reading).Contains(name), reading + ": " + string.Join(" ", candidates.Lookup(reading)));
    }

    [Fact]
    public static void Issue1512_LearnedNoteDoesNotSplitJapaneseWord()
    {
        var memory = new LanguageMemory(null);
        // 環境によって未学習の note 自体が英語と判定されるため、学習時は日本語に見える状態から F10 で直す。
        var teach = new TypingHarness.Keyboard(languages: memory) { Manual = true };
        teach.Type("note");
        teach.Press(VirtualKeys.F10);
        teach.Press(VirtualKeys.Return);
        Assert.Equal("note", teach.Host.Document, "F10 で英字にして確定する");
        Assert.True(memory.Get("note") == true, "英語の学習が有効");
        foreach (var live in new[] { false, true })
        {
            foreach (var (typed, expected) in new[]
            {
                ("konotennmo", "このてんも"), ("konotenmo", "このてんも"),
                ("sonotennmo", "そのてんも"), ("konotennki", "このてんき"),
                ("donotenpo", "どのてんぽ"), ("anotensai", "あのてんさい"),
                ("sonotesuto", "そのてすと"), ("konotesuto", "このてすと"),
            })
            {
                var keyboard = new TypingHarness.Keyboard(live: live, languages: memory);
                keyboard.Type(typed + "\n");
                Assert.Equal(expected, keyboard.Host.Document, typed + " は日本語のまま");
            }
        }
        var english = new TypingHarness.Keyboard(languages: memory);
        english.Type("note\n");
        Assert.Equal("note", english.Host.Document, "単独の note は学習どおり英語");
        var mixed = new TypingHarness.Keyboard(languages: memory);
        mixed.Type("notewomiru\n");
        Assert.True(mixed.Host.Document.StartsWith("noteを", StringComparison.Ordinal), "助詞を伴う note も英語: " + mixed.Host.Document);
        var settings = new Settings { LiveConversion = true, UseZenzai = false };
        var session = new TestSession(() => settings, services: new CompositionServices { Languages = memory });
        foreach (var c in "konotennmo") session.HandleKey(char.ToUpperInvariant(c), c, false, false, false, false);
        var enter = session.HandleKey(VirtualKeys.Return, null, false, false, false, false);
        Assert.Equal("このてんも", enter.Commits.Single().Text, "IME の入力セッションでも日本語のまま");
    }

    [Fact]
    public static void Issue959_VersionCandidate_CanBeSelectedAndCommitted()
    {
        foreach (var live in new[] { false, true })
        {
            foreach (var typed in new[] { "ba-jon", "ba-jonn", "ba-zyonn" })
            {
                var k = new TypingHarness.Keyboard(live: live,
                    moreCandidates: reading => reading == "ばーじょん" ? ["バージョン", "Mozc-test"] : []);
                var expected = k.VersionCandidate;
                k.Type(typed + " ");
                var view = k.Host.View!;
                Assert.True(view.Converting, typed + ": 変換中");
                Assert.True(view.Candidates.Contains(expected), typed + ": " + string.Join(" ", view.Candidates));
                Assert.Equal(1, view.Candidates.Count(c => c == expected), "版の候補を重複させない");
                Assert.True(view.Candidates.Contains("バージョン"), "普通のカタカナの候補も残す");
                Assert.True(view.Candidates.Contains("Mozc-test"), "変換エンジンの版の候補も残す");
                k.SelectCandidate(view.Candidates.ToList().IndexOf(expected));
                k.Press(VirtualKeys.Return);
                Assert.Equal(expected, k.Host.Document, typed);
            }
        }
    }

    [Fact]
    public static void Issue959_VersionCandidate_LiveConversionCommitsKatakana()
    {
        // ライブ変換では、カタカナの「バージョン」を版の候補より前に出し、そのまま確定しても版にしない (Meltype の版を打ちたいことはまれ)
        foreach (var typed in new[] { "ba-jon", "ba-jonn", "ba-zyonn" })
        {
            var k = new TypingHarness.Keyboard(live: true,
                moreCandidates: reading => reading == "ばーじょん" ? ["バージョン", "Mozc-test"] : []);
            var version = k.VersionCandidate;
            k.Type(typed + " ");
            var candidates = k.Host.View!.Candidates.ToList();
            Assert.True(candidates.IndexOf("バージョン") is >= 0 and var katakana && katakana < candidates.IndexOf(version), typed + ": " + string.Join(" ", candidates));
            k.Press(VirtualKeys.Return);
            Assert.True(k.Host.Document != version, typed + ": " + k.Host.Document);
        }
    }

    [Fact]
    public static void Issue959_VersionCandidate_DoesNotChangeOtherInput()
    {
        foreach (var typed in new[] { "version", "ba-jonappu", "ba-" })
        {
            var k = new TypingHarness.Keyboard();
            var expected = k.VersionCandidate;
            k.Type(typed + " ");
            Assert.True(k.Host.View?.Candidates.Contains(expected) != true, typed + ": ほかの読みには版を出さない");
        }
        var english = new TypingHarness.Keyboard();
        english.Type("version\n");
        Assert.Equal("version", english.Host.Document);
    }

    /// <summary>Mozc のように「ばーじょん」を「バージョン」にする変換エンジン (版番号は学習しない)。</summary>
    private sealed class VersionConverter : TestConverter
    {
        public override string? Convert(string reading, string? before) => reading switch
        {
            "ばーじょん" => "バージョン",
            "むかしの" => "昔の",
            "むかしのばーじょん" => "昔のバージョン",
            _ => null,
        };
        public override IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? before) => reading switch
        {
            "むかしのばーじょん" => [new("むかしの", "昔の"), new("ばーじょん", "バージョン")],
            "ばーじょん" => [new(reading, "バージョン")],
            _ => null,
        };
    }

    [Fact]
    public static void Issue1488_OldVersionInHistoryDoesNotOverrideNormalConversion()
    {
        // 前の版で Meltype や Mozc の版を選んだ履歴が残っていても (conversions.json)、通常の「バージョン」にする
        using var directory = new TempDirectory();
        foreach (var old in new[] { "Meltype-1.4.1-pre.2", "Mozc-3.34.6239.102+24.11.oss" })
        {
            var path = directory.Write("conversions.json", $"{{\"ばーじょん\":{{\"Text\":\"{old}\",\"Used\":\"2026-11-01T00:00:00Z\"}}}}");
            var history = new ConversionHistory(path);
            File.Delete(path);
            foreach (var live in new[] { false, true })
            {
                var keyboard = new TypingHarness.Keyboard(live: live, history: history, converter: new VersionConverter());
                keyboard.Type("mukasinoba-jonn ");
                Assert.Equal("昔のバージョン", keyboard.Host.View!.Text, old);
                keyboard.Press(VirtualKeys.Return);
                Assert.Equal("昔のバージョン", keyboard.Host.Document, old);
            }
            var standalone = new TypingHarness.Keyboard(history: history, converter: new VersionConverter());
            standalone.Type("ba-jonn ");
            Assert.Equal("バージョン", standalone.Host.View!.Text, old);
            Assert.True(standalone.Host.View.Candidates.Contains(standalone.VersionCandidate), "現在の版は引き続き選べる");
        }
    }

    [Fact]
    public static void Issue1488_SelectingVersionIsNotRemembered()
    {
        var history = new ConversionHistory(null);
        var phrases = new PhraseHistory(null);
        var keyboard = new TypingHarness.Keyboard(history: history, converter: new VersionConverter(), predictor: new Predictor(phrases, null, history));
        keyboard.Type("ba-jonn ");
        var version = keyboard.VersionCandidate;
        var index = keyboard.Host.View!.Candidates.ToList().IndexOf(version);
        Assert.True(index > 0, "現在の版は通常の候補より後ろにある");
        keyboard.SelectCandidate(index);
        keyboard.Press(VirtualKeys.Return);
        Assert.Equal(version, keyboard.Host.Document, "明示的に選んだ版は確定できる");
        Assert.True(history.Get("ばーじょん") is null, "変換履歴には覚えない");

        // 版は入力の全体が ばーじょん のときだけ出す。普通の「昔のバージョン」は覚える
        keyboard.Type("mukasinoba-jonn ");
        keyboard.Press(VirtualKeys.Right);
        Assert.True(!keyboard.Host.View!.Candidates.Contains(version), "文の途中の ばーじょん には版を出さない");
        keyboard.Press(VirtualKeys.Return);
        Assert.True(phrases.StartingWith("むかしの").Contains("昔のバージョン"), "通常の語句は覚える");
    }

    [Fact]
    public static void Issue1488_OldVersionIsNotPredicted()
    {
        // 前の版で覚えた版番号は、予測の候補に出さない (更新後は古い版になる)
        var history = new ConversionHistory(null);
        history.Remember("ばーじょん", "Meltype-1.4.1-pre.2");
        history.Remember("ばーじょんあっぷ", "バージョンアップ");
        var phrases = new PhraseHistory(null);
        phrases.Remember("むかしのばーじょん", "昔のMeltype-1.4.1-pre.5");
        phrases.Remember("むかしのばーじょんあっぷ", "昔のバージョンアップ");
        var predictor = new Predictor(phrases, null, history);
        Assert.Equal("バージョンアップ", string.Join(",", predictor.PredictJapanese("ばーじょ")));
        Assert.Equal("昔のバージョンアップ", string.Join(",", predictor.PredictJapanese("むかしのばー")));
    }

    [Fact]
    public static void CompositionSize_LargerChoicesAreSaved()
    {
        // 変換ボックスの文字をもっと大きくしたい (issue #164): 特大・最大 を選べて、保存しても残る
        using var directory = new TempDirectory();
        var path = directory.File("config.json");
        foreach (var size in new[] { CompositionSize.ExtraLarge, CompositionSize.Huge })
        {
            new Settings { CompositionSize = size }.Save(path);
            Assert.Equal(size, Settings.Load(path).CompositionSize);
        }
    }

    [Fact]
    public static void CompositionFont_IsSaved()
    {
        // 変換ボックスのフォントを変えたい (issue #165): 既定は空 (Yu Gothic UI)、選んだフォントは保存しても残る
        Assert.Equal("", new Settings().CompositionFont);
        using var directory = new TempDirectory();
        var path = directory.File("config.json");
        new Settings { CompositionFont = "Meiryo UI" }.Save(path);
        Assert.Equal("Meiryo UI", Settings.Load(path).CompositionFont);
    }

    [Fact]
    public static void CompositionAppearance_IsSavedByName()
    {
        // 変換ボックスの色 (ライト / Windows に合わせる)・不透明度・カーソルの上に出す (issue #39): 既定は今までどおりで、選んだ値は名前で保存して残る
        var defaults = new Settings();
        Assert.Equal(CompositionTheme.Dark, defaults.CompositionTheme);
        Assert.Equal(CompositionOpacity.Opaque, defaults.CompositionOpacity);
        Assert.Equal(1.0, defaults.CompositionOpacityValue);
        using var directory = new TempDirectory();
        var path = directory.File("config.json");
        new Settings { CompositionTheme = CompositionTheme.System, CompositionOpacity = CompositionOpacity.Percent80, CompositionPlacement = CompositionPlacement.AboveCaret }.Save(path);
        var json = File.ReadAllText(path);
        Assert.True(json.Contains("\"CompositionTheme\": \"System\"") && json.Contains("\"CompositionOpacity\": \"Percent80\"") && json.Contains("\"AboveCaret\""), json);
        var loaded = Settings.Load(path);
        Assert.Equal(CompositionTheme.System, loaded.CompositionTheme);
        Assert.Equal(CompositionOpacity.Percent80, loaded.CompositionOpacity);
        Assert.Equal(0.8, loaded.CompositionOpacityValue);
        Assert.Equal(CompositionPlacement.AboveCaret, loaded.CompositionPlacement);
        foreach (var (theme, opacity) in new[] { (CompositionTheme.Light, CompositionOpacity.Percent90), (CompositionTheme.Dark, CompositionOpacity.Percent70) })
        {
            new Settings { CompositionTheme = theme, CompositionOpacity = opacity }.Save(path);
            Assert.Equal(theme, Settings.Load(path).CompositionTheme);
            Assert.Equal(opacity, Settings.Load(path).CompositionOpacity);
        }
    }

    [Fact]
    public static void CompositionTheme_FollowsWindowsOnlyWhenAsked()
    {
        // 「Windows の設定に合わせる」は Windows のアプリ モードどおり (読めなければダーク)。ライト / ダークは Windows の設定によらない
        Assert.True(!new Settings().CompositionIsLight(true), "既定はダーク");
        Assert.True(new Settings { CompositionTheme = CompositionTheme.Light }.CompositionIsLight(false), "ライト");
        var system = new Settings { CompositionTheme = CompositionTheme.System };
        Assert.True(system.CompositionIsLight(true), "Windows がライト");
        Assert.True(!system.CompositionIsLight(false), "Windows がダーク");
        Assert.True(!system.CompositionIsLight(null), "読めなければダーク");
    }

    [Fact]
    public static void DoubledUnitAfterNumber_ShowsLettersWhileTyping()
    {
        // 50cc を打っている途中に 50っc と出ていた (issue #130)。確定した結果は直っていたが、途中の表示も 50cc にする
        var k = new TypingHarness.Keyboard();
        k.Type("50cc");
        Assert.Equal("50cc", k.Showing);
        k.Type("genntuki\n");
        Assert.Equal("50ccげんつき", k.Host.Document);
        // mm は mmol の打ちかけかもしれないので、今までどおり続きを待つ
        k = new TypingHarness.Keyboard();
        k.Type("2mmol\n");
        Assert.Equal("2mmol", k.Host.Document);
        // mm の後ろに日本語が続けば、確定した結果は単位の mm
        k = new TypingHarness.Keyboard();
        k.Type("10mmdesu");
        Assert.Equal("10mmです", k.Showing);
        // c 1 つは単位の打ちかけとして英字のまま
        k = new TypingHarness.Keyboard();
        k.Type("5c");
        Assert.Equal("5c", k.Showing);
    }

    [Fact]
    public static void AcronymThenRomaji_IsJapanese()
    {
        // 大文字の略語の後ろのローマ字 (AInituite → AIについて: issue #129)。
        // AIde を英単語 aide、AInit を init と読んで、後ろまで英字にしていた
        TypingHarness.AssertCommitted(
            ("AInituite", "AIについて"), ("AInitsuite", "AIについて"), ("AIdekiru", "AIできる"), ("GPTnituite", "GPTについて"),
            ("AIde", "AIで"), ("iOSdekiru", "iOSできる"),
            // 略語に英単語が続くもの・英文の中の略語は英語のまま
            ("HTTPserver", "HTTPserver"), ("GPT is great", "GPT is great"), ("use HTTPS for login", "use HTTPS for login"));
    }

    [Fact]
    public static void ShortHeadThenCapital_IsName()
    {
        // #266: McAfeeto が McA|feeto で切れて McAふぇえと になっていた。Mc・Le の後ろの大文字で終わる頭 (McA・LeB) は略語ではなく名前の途中
        TypingHarness.AssertCommitted(
            ("McAfeeto", "McAfeeと"), ("McAfeewo", "McAfeeを"), ("McAfeede", "McAfeeで"), ("LeBronde", "LeBronで"),
            // 英単語 + 大文字 1 文字・大文字が続く略語は今までどおり区切る
            ("PlanBdeiku", "PlanBでいく"), ("TypeAnohou", "TypeAのほう"), ("OrpCde", "OrpCで"), ("oRPCde", "oRPCで"), ("ORPCde", "ORPCで"),
            ("OCRwoshi", "OCRをし"), ("DeNAde", "DeNAで"), ("OpenAIno", "OpenAIの"), ("Anisiyouka", "Aにしようか"), ("MrXde", "MrXで"),
            ("McAfee", "McAfee"), ("McKinseyde", "McKinseyで"), ("McDonaldsde", "McDonaldsで"));

        var typing = new TypingHarness.Keyboard();
        typing.Type("McAfeeto");
        Assert.Equal("McAfeeと", typing.Showing);
    }

    [Fact]
    public static void AllowInjectedInput_IsSharedAndOffByDefault()
    {
        // 遠隔操作 (AnyDesk・VNC) のキーも処理する設定 (issue #110)。既定は OFF、保存して残り、全プロファイル共通
        using var directory = new TempDirectory();
        var path = directory.Write("config.json", "{}");
        Assert.True(!Settings.Load(path).AllowInjectedInput, "既存の設定ファイルでは OFF");
        var settings = new Settings { AllowInjectedInput = true };
        settings.Clone().Normalize().Save(path);
        Assert.True(Settings.Load(path).AllowInjectedInput, "保存・複製・読み込みで設定が残る");
        var profile = settings.Normalize().AddProfile("仕事用")!;
        profile.AllowInjectedInput = false;
        Assert.True(!profile.SwitchProfile(Settings.DefaultProfileName).AllowInjectedInput, "全プロファイル共通の設定");
    }

    [Fact]
    public static void JsonFiles_ReadWithGeneratedMetadata()
    {
        // Mac・Linux (NativeAOT) で config.json・languages.json・conversions.json が読めず、上書きで消えていた (issue #151)。
        // 読み書きをビルド時に作った型の情報 (ソース生成) に変えたので、今までの形式のファイルがそのまま読めることを確かめる
        using var directory = new TempDirectory();
        var config = directory.Write("config.json", "{\n  // コメント\n  \"FileLog\": true,\n  \"Mode\": \"Keyboard\",\n  \"Punctuation\": \"FullWidthCommaPeriod\",\n  \"AppRules\": [{ \"Process\": \"code.exe\", \"Profile\": \"Code\" }],\n}");
        var settings = Settings.Load(config);
        Assert.True(settings.FileLog, "FileLog");
        Assert.Equal(PunctuationStyle.FullWidthCommaPeriod, settings.Punctuation);
        Assert.Equal(AppProfile.Code, settings.ProfileFor("code.exe"));
        Assert.True(!File.Exists(config + ".broken"), "壊れたとみなさない");
        settings.Save(config);
        Assert.True(File.ReadAllText(config).Contains("\"Punctuation\": \"FullWidthCommaPeriod\""), "列挙型は名前で保存する");

        var languages = directory.Write("languages.json", "{\"emoji\":{\"English\":true,\"Used\":\"2026-10-01T00:00:00Z\",\"Count\":3,\"Explicit\":true}}");
        Assert.Equal(true, new LanguageMemory(languages).Get("emoji"));

        var conversions = directory.Write("conversions.json", "{\"ごかん\":{\"Text\":\"互換\",\"Used\":\"2026-10-01T00:00:00Z\"}}");
        var history = new ConversionHistory(conversions);
        Assert.Equal("互換", history.Get("ごかん"));
        history.Remember("きごう", "記号");
        Assert.Equal("互換", new ConversionHistory(conversions).Get("ごかん"), "保存しても前の学習が残る");
    }

    [Fact]
    public static void UnitsAfterNumbers_StayLetters()
    {
        // 単位 (mm、min) が打ちにくく、日本語になることがあった (10mmで → 10っまで、5min → 5みん)。
        TypingHarness.AssertCommitted(
            ("10mmde", "10mmで"), ("kyouha10mmdesu", "きょうは10mmです"), ("5min", "5min"), ("3mol", "3mol"), ("2mmol", "2mmol"),
            ("100mlnomizu", "100mlのみず"), ("3nin", "3にん"), ("1man", "1まん"), ("10mina", "10みな"), ("5ko", "5こ"),
            // cc も 1 語の単位 (50cc原付 が 50っc原付 になっていた: issue #130)。ppm・ppb・ppt も同じく促音になっていた
            ("50cc", "50cc"), ("50ccgenntuki", "50ccげんつき"), ("150ccdattara", "150ccだったら"), ("50ccwokatta", "50ccをかった"),
            ("100ppm", "100ppm"), ("50ppbhikaku", "50ppbひかく"),
            // 数字の後ろでない っ (ccha・tchi 系) は今までどおりかな
            ("cchau", "っちゃう"), ("yacchatta", "やっちゃった"), ("50ccha", "50ccは"), ("50ccchan", "50ccちゃん"));
    }

    [Fact]
    public static void ParticleDoesNotSplitEnglishWord()
    {
        TypingHarness.AssertCommitted(
            ("ashitadebug", "あしたdebug"), ("kyoudeploy", "きょうdeploy"), ("kyoudesign", "きょうdesign"), ("kyoudelete", "きょうdelete"),
            // 付属語の綴りと合わせても english.txt の語にならない英単語の前の付属語は残す
            ("iedeiPhone", "いえでiPhone"), ("kokodevote", "ここでvote"), ("korewotoken", "これをtoken"), ("kyoudemo", "きょうでも"));
    }


    [Fact]
    public static void IosBoundary_PreservesAdjectiveEnding()
    {
        TypingHarness.AssertCommitted(
            ("atarasiiOS", "あたらしいOS"),
            ("ureshiiOS", "うれしいOS"),
            ("atarasiiiOS", "あたらしいiOS"),
            ("iiiOS", "いいiOS"),
            ("iiiPhone", "いいiPhone"),
            ("ookiiiPad", "おおきいiPad"),
            ("kawaiiiPhone", "かわいいiPhone"),
            ("korehaiOS", "これはiOS"),
            // 未然形 + し の読みの語 (むかし・かれし・おかし) の後ろの英単語
            ("mukashiiPhone", "むかしiPhone"),
            ("kareshiiOS", "かれしiOS"),
            ("okashiApp", "おかしApp"),
            ("iOSdekiru", "iOSできる"));
    }

    [Fact]
    public static void CountersAfterNumbers_StayJapanese()
    {
        // 数字の後ろの pun が英単語になり、30pungo が 30punご、1punkan が 1punかん になっていた
        TypingHarness.AssertCommitted(
            ("30pungo", "30ぷんご"), ("30pungonikaeru", "30ぷんごにかえる"), ("1jikan30punmae", "1じかん30ぷんまえ"),
            ("1punkan", "1ぷんかん"), ("30punkan", "30ぷんかん"), ("1ponn", "1ぽん"), ("3biki", "3びき"),
            // 境界: 助数詞で始まる英単語・カタカナで書く単位・1 文字の助数詞 (ぱ = 羽) と同じ綴りは英語のまま
            ("1punkrock", "1punkrock"), ("1page", "1page"), ("8bit", "8bit"), ("2pa", "2pa"));
    }


    [Fact]
    public static void TesterReports_20261003()
    {
        // テスターの報告 (2026-10-03): これあれか、開きの記号の全角、Ah!、swingin'、a / u / r
        foreach (var (typed, expected) in new[]
        {
            ("koreareka", "これあれか"), ("koreade", "koreaで"),
            ("\"uchiagebanashihaGo Through!\"", "\"うちあげばなしはGo Through!\""), ("(Ooh Let's Think wow...) ", "(Ooh Let's Think wow...) "),
            ("(chuui)", "(ちゅうい)"), ("\"kyouhaGo!\"tteitta", "\"きょうはGo!\"っていった"),
            ("1. Ah! Ah!", "1. Ah! Ah!"), ("ahoka", "あほか"),
            ("Swingin'", "Swingin'"), ("rockin' and rollin'", "rockin' and rollin'"),
            ("A fool a fool a, for u", "A fool a fool a, for u"), ("how r u", "how r u"), ("kyouhau", "きょうはう"),
            ("atarashiiPCwokatta", "あたらしいPCをかった"), ("iPhonewokatta", "iPhoneをかった"),
            ("toshiteOCRwoshi,amerikagonaruEnglishwohappyni", "としてOCRをし、あめりかごなるEnglishをhappyに"), ("Tokyonisumu", "Tokyoにすむ"),
            ("motometeSNSde", "もとめてSNSで"), ("shilyowhugaltsucowhu", "しょうがっこう"), ("dochiramouserga", "どちらもuserが"), ("macOSnoupdate", "macOSのupdate"),
            ("tabetemitaidesupart1026beta", "たべてみたいですpart1026beta"), ("kaibunsyorta2026kotosimo", "かいぶんしょrta2026ことしも"), ("PS5wokaitai", "PS5をかいたい"),
            ("cyiisai", "ちぃいさい"), ("yiu", "いう"), ("wu", "う"), ("ceito", "せいと"),
            ("translatebot[Thinking is thinking]", "translatebot「Thinking is thinking」"), ("fuwafuwanacornyorifuwafuwanachocolatenohougayum", "ふわふわなcornよりふわふわなchocolateのほうがyum"),
            ("hey yo say!", "hey yo say!"), ("korosuzobot", "ころすぞbot"),
            ("appuruulottitukereba", "あっぷるうぉっちつければ"), ("JapanesetoEnglishwohodohodonimazetahougagoodkamoshirenai", "JapaneseとEnglishをほどほどにまぜたほうがgoodかもしれない"), ("JavaScriptwokaku", "JavaScriptをかく"), ("iPaddeiisonnnadekakunakute", "iPadでいいそんなでかくなくて"), ("atohahelppe-jitoka", "あとはhelpぺーじとか"), ("HHireta", "HHいれた"), ("grokga", "grokが"), ("cwdde", "cwdで"), ("pwdde", "pwdで"), ("cwdga", "cwdが"), ("grokniyoruto", "grokによると"), ("guri-nnshanottara51kmijoukukan", "ぐりーんしゃのったら51kmいじょうくかん"), ("shitaraavgadete", "したらavがでて"), ("jimotogeoguessershitetara", "じもとgeoguesserしてたら"), ("jiketsurtashite", "じけつrtaして"),
            // Issue #375: 知らない英字の語の最後の文字と助詞の頭が同じ (cwd + de) でも区切る (語の頭から読めないので っ の綴りではない)
            // summary.json (2026-10-05): 音の途中から始まる英単語 (kara|na|l の anal、da|me|x の amex) で小書き文字が崩れていた
            ("yakaranala", "やからなぁ"), ("damexe", "だめぇ"), ("hotelya", "hotelや"),
            // Issue #104: 英単語 (moral) の最後の l + tu が っ にならなかった。英単語 + つ (hotel|tukau) は今までどおり
            ("moraltute", "もらって"), ("hoteltukau", "hotelつかう"), ("hoteltsukau", "hotelつかう"), ("mailtukau", "mailつかう"), ("realtukau", "realつかう"), ("tooltukau", "toolつかう"),
            // Issue #218: 英単語 (hotel・total) の後ろでわざわざ打った ltu が、l の重なり (te|ll = tell) で英字になっていた
            ("hotelltu", "hotelっ"), ("hotelltsu", "hotelっ"), ("totalltute", "totalって"), ("welltuned", "welltuned"),
            // Issue #220: 表示では tabで なのに、確定すると打ち間違いとして たべ に直されていた
            ("tabde", "tabで"), ("tabga", "tabが"), ("kyouhatabdeyaru", "きょうはtabでやる"), ("tabete", "たべて"),
            // 伸ばす音の う + について (そう|u|ni|t の unit) で、t と s が つ にならず英単語 unit になっていた。英単語 + する (commit|する) は今までどおり
            ("sounitsuite", "そうについて"), ("hontounitsukareta", "ほんとうにつかれた"), ("kaijounitsukuto", "かいじょうにつくと"), ("kyouhacommitsuru", "きょうはcommitする"), ("editsuru", "editする"),
            // 笑いの w (文末の w が消えていた、ww が っw になっていた)。英単語の最後の w はそのまま
            ("kiyagattaw", "きやがったw"), ("daneww", "だねww"), ("toottawwwww", "とおったwwwww"), ("wwww", "wwww"), ("kitaww!", "きたww！"), ("new", "new"), ("aww", "aww"),
            // 読めない略語の最後の c + は・や (vrc|ya が vr|ちゃ になっていた)。読める語 (まち) と大文字の略語の後ろ (EDちゃう) は分けない
            ("vrcyaranai", "vrcやらない"), ("vchairu", "vcはいる"), ("pcha", "pcは"), ("machi", "まち"), ("ochaire", "おちゃいれ"), ("EDchau", "EDちゃう"),
            ("everyonenohatsugen", "everyoneのはつげん"),
            // 英語の歌詞: 行の始めの I'll の後ろ (I'll ご になっていた)、riverside, (river しで、 になっていた)
            ("I'll go to see you again tomorrow", "I'll go to see you again tomorrow"), ("by the riverside, I'm sitting", "by the riverside, I'm sitting"),
            ("shirigaru teenage girl", "しりがるteenage girl"), ("bakudannnihanarenai oh no!", "ばくだんにはなれないoh no!"),
            // 英文の中の短い語 + 記号 (let's go! の go が ご になっていた)。日本語の後ろの記号は今までどおり全角
            ("let's go!", "let's go!"), ("I said no?", "I said no?"), ("sorena!", "それな！"), ("nande?", "なんで？"),
            // 記号の前・確定時の笑いの w (きたw！ の w が確定で消えていた)
            ("kitaw!", "きたw！"), ("hontow?w", "ほんとw？w"),
            // readings.txt に手で足した読み (dictionaries/readings-extra.txt)
            ("ryokai", "りょかい"), ("hontonisugoi", "ほんとにすごい"),
            // Issue #1216: not|とっている になっていた。Issue #1193: えんv になっていた
            ("nottotteiru", "のっとっている"), ("env", "env"),
            // 略語 + 日本語 + 記号は今までどおり (BE|かな？ が BEkana？ になっていた)
            ("tougouhandakaraBEkana?", "とうごうはんだからBEかな？"), ("fubusangaXshisuginadakenanda!!", "ふぶさんがXしすぎなだけなんだ！！"), ("tsubemyunorevancedtsukatteru", "つべみゅのReVancedつかってる"),
            // テスターの報告 (2026-10-05): 英語のユーザー名が打てない。@ の後ろ (メンション)・_ の入った語は英字のまま
            ("@kuraido", "@kuraido"), ("@una08142009 arigatou", "@una08142009 ありがとう"), ("upah_setu", "upah_setu"), ("cafely_latte", "cafely_latte"),
            // メールアドレスは @ の前も英字のまま (issue #59。前は たろ@... だった。例には example.com を使う)
            ("taro@example.com", "taro@example.com"), ("@akisamesan", "@akisamesan"),
            // Issue #12: ローマ字として読めてしまう英単語 (feature → ふぇあつれ)。日本語の中でも英字
            ("feature", "feature"), ("future", "future"), ("nature", "nature"), ("remote", "remote"), ("online", "online"),
            ("atarashiifeaturewotsuika", "あたらしいfeatureをついか"), ("kyouharemotedesu", "きょうはremoteです"),
        })
        {
            // 先頭の @ の語 (#193) はそのままアプリへ渡すので、ここは変換ボックスに入れたときの扱いを確かめる。
            var k = new TypingHarness.Keyboard { SigilWords = false };
            k.Type(typed + "\n");
            // 変換ボックスが空のときの Enter は、改行としてアプリに届く
            Assert.Equal(expected, k.Host.Document.TrimEnd('\n'), typed);
        }
    }

    [Fact]
    public static void ShortWord_ChosenFromCandidates_IsLearnedOnSecondTime()
    {
        // 変換の候補から go を英字で選んだだけで覚えると、日本語の中まで英字になりやすい (にほんgo)。2 文字の語は 2 回で覚える。
        var memory = new LanguageMemory(null) { IsReadableRomaji = _ => true };
        memory.Remember("go", english: true);
        Assert.Equal(null, memory.Get("go"), "1 回目はまだ覚えない");
        Assert.True(!memory.Entries().Single().Active, "一覧では「2 回目を待っている」");
        memory.Remember("go", english: true);
        Assert.Equal(true, memory.Get("go"), "2 回目で英語として覚える");
        memory.Remember("no", english: true, context: true);
        Assert.Equal(null, memory.Get("no", context: true), "文脈ごとに分けても、1 回目はまだ覚えない");
        Assert.True(!memory.Entries().Single(e => e.Word == "no").Active, "文脈ごとに分けても、一覧では「2 回目を待っている」");
        memory.Remember("to", english: true, explicitChoice: true);
        Assert.Equal(true, memory.Get("to"), "F10 ではっきり直したら 1 回で覚える");
        memory.Remember("api", english: true);
        Assert.Equal(true, memory.Get("api"), "3 文字以上は今までどおり 1 回で覚える");
        memory.Remove(["go"]);
        Assert.Equal(null, memory.Get("go"), "一覧から消したら忘れる");
    }

    [Fact]
    public static void ShiftSpace_ConvertsEnglishWordAsRomaji()
    {
        // 英字と判定された語も変換できるように: Shift+Space でローマ字として読んで変換する。
        var memory = new LanguageMemory(null);
        memory.Remember("go", english: true, explicitChoice: true);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("go");
        k.TypeKeys((VirtualKeys.Space, true));
        k.Type("\n");
        Assert.Equal("ご", k.Host.Document, "Shift+Space で日本語の候補が先頭");
        Assert.Equal(false, memory.Get("go"), "日本語で確定したので、次から日本語");
    }

    [Fact]
    public static void F6_TeachesJapanese()
    {
        var memory = new LanguageMemory(null);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("google");
        k.Press(VirtualKeys.F6);
        k.Type("\n");
        Assert.Equal("ごおgぇ", k.Host.Document);
        Assert.Equal(false, memory.Get("google"), "F6 でかなにして確定したので覚える");
        var next = new TypingHarness.Keyboard(languages: memory);
        next.Type("google");
        // 見せるのは Enter で確定する形
        Assert.Equal("ごおgぇ", next.Showing);
    }

    [Fact]
    public static void ExplicitEnglish_BeatsLattice()
    {
        var memory = new LanguageMemory(null);
        // すし はよく使う日本語の語なので、F10 で直しても 2 回で覚える
        memory.Remember("sushi", english: true, explicitChoice: true);
        memory.Remember("sushi", english: true, explicitChoice: true);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("sushi");
        Assert.Equal("sushi", k.Showing);
        k.Type("\n");
        Assert.Equal("sushi", k.Host.Document);
    }

    [Fact]
    public static void UserJapaneseTxt_IsJapaneseWord()
    {
        using var directory = new TempDirectory();
        string Segments(CompositionDetector detector)
        {
            var text = new Conversion.CompositionTextState();
            var env = TestSupport.Env(detector);
            foreach (var c in "game") text = CompositionText.Append(text, c);
            return string.Join("|", CompositionText.Segments(CompositionText.Read(text, env), env).Select(s => (s.IsEnglish ? "EN:" : "JA:") + s.Raw));
        }
        Assert.Equal("EN:game", Segments(CompositionDetector.CreateDefault(directory.Path)));
        directory.Write("japanese.txt", "game\n");
        Assert.Equal("JA:game", Segments(CompositionDetector.CreateDefault(directory.Path)), "ユーザーの japanese.txt の語は日本語の語");

        // 読みの途中 (さくらざ・ぱぱっ) が同梱の辞書の語の頭でなくても、登録した語の最後まで探す
        directory.Write("japanese.txt", "sakurazaka\npapatto\n");
        directory.Write("english.txt", "sakurazaka\npapatto\n");
        var registered = CompositionDetector.CreateDefault(directory.Path);
        foreach (var (typed, expected) in new[] { ("sakurazaka", "さくらざか"), ("papatto", "ぱぱっと") })
        {
            var text = new Conversion.CompositionTextState();
            var env = TestSupport.Env(registered);
            foreach (var c in typed) text = CompositionText.Append(text, c);
            Assert.Equal(expected, CompositionText.Display(CompositionText.Read(text, env), env, true), typed);
        }
    }

    [Fact]
    public static void SingleLetterA_IsEnglishOnlyAfterEnglish()
    {
        foreach (var (before, expected) in new[] { ("", "あ"), ("I have ", "a") })
        {
            var k = new TypingHarness.Keyboard();
            k.Host.PrecedingText = before;
            k.Type("a\n");
            Assert.Equal(expected, k.Host.Document, $"「{before}」の後ろの a");
        }
    }

    [Fact]
    public static void EnglishWordSuru_KeepsEnglishWhileTyping()
    {
        foreach (var word in new[] { "test", "commit", "deploy", "merge", "build", "push" })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(word);
            foreach (var (keys, expected) in new[] { ("s", "s"), ("u", "す"), ("r", "すr"), ("u", "する") })
            {
                k.Type(keys);
                Assert.Equal(word + expected, k.Showing, $"{word}{expected} を打っている途中");
            }
        }
        var shite = new TypingHarness.Keyboard();
        shite.Type("testshi");
        foreach (var (keys, expected) in new[] { ("t", "testしt"), ("e", "testして") })
        {
            shite.Type(keys);
            Assert.Equal(expected, shite.Showing, $"{expected} を打っている途中");
        }
    }

    [Fact]
    public static void EnglishWordPrefix_StaysEnglishWhileTyping()
    {
        foreach (var (typed, expected) in new[] { ("insta", "insta"), ("instal", "instal"), ("mits", "みts"), ("mala", "まぁ") })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, $"{typed} を打っている途中");
        }
    }

    [Fact]
    public static void F6_AfterLatticeSplitsUnit()
    {
        foreach (var (typed, rights, expected) in new[]
        {
            ("mainnipushsuru", 2, "main|に|ぷsh|する"),
            ("soredemedalsha", 1, "それで|めだls|は"), // 単位は sha、ラティスは medals|ha
        })
        {
            var k = new TypingHarness.Keyboard { FunctionKeysAffectSelectedClause = true };
            k.Type(typed + " ");
            while (k.Host.View!.SelectedClause > 0) k.Press(VirtualKeys.Left);
            for (var i = 0; i < rights; i++) k.Press(VirtualKeys.Right);
            k.Press(VirtualKeys.F6);
            Assert.Equal(expected, string.Join("|", k.Host.View!.Clauses!), typed);
        }
    }

    [Fact]
    public static void Backspace_AfterLatticeSplitsUnit()
    {
        foreach (var (typed, shown, afterBackspace) in new[]
        {
            ("pythonno", "pythonの", "python"), // 単位は nn|o、ラティスは python|no
            ("soredemedalsha", "それでmedalsは", "それでmedals"), // 単位は sha、ラティスは medals|ha
        })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed);
            Assert.Equal(shown, k.Showing, typed);
            k.Type("\b");
            Assert.Equal(afterBackspace, k.Showing, typed);
        }
    }
}

public static class RawCandidateTests
{
    [Fact]
    public static void Conversion_OffersTypedLetters_AndLearns()
    {
        var memory = new LanguageMemory(null);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("tao ");
        var candidates = k.Host.View!.Candidates;
        Assert.True(candidates.Contains("tao") && candidates.Contains("ｔａｏ"), $"候補に打ったままの英字と全角の英字: {string.Join(" ", candidates)}");
        // Space を連打して英字まで送る
        for (var i = 0; i < 10 && k.Host.View!.Candidates[k.Host.View.SelectedIndex] != "tao"; i++) k.Press(VirtualKeys.Space);
        k.Type("\n");
        Assert.Equal("tao", k.Host.Document);
        Assert.Equal(true, memory.Get("tao"), "英字を選んで確定したので覚える");
    }

    [Fact]
    public static void EnglishWordEndingInN_BeforeParticle()
    {
        foreach (var (typed, expected) in new[] { ("pythonnobug", "pythonのbug"), ("kotlinnihenkou", "kotlinにへんこう"), ("kannji", "かんじ"), ("konnnichiha", "こんにちは") })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, typed);
        }
    }
}

public static class RomajiTypoTests
{
    [Fact]
    public static void Issue2461_TypedLettersAreCommittedAsShown()
    {
        // ローマ字の打ち間違いは直さない (#2527)。見えている子音のまま確定する (anb は あんb: issue #2461)
        TypingHarness.AssertCommitted(
            ("anb", "あんb"), ("kanb", "かんb"), ("anm", "あんm"), ("anh", "あんh"),
            ("a-nb", "あーんb"),
            // かなの後ろの 1 つの w は笑いとして残す (余計な 1 文字として消して くさ になっていた)
            ("kusaw", "くさw"),
            ("onegaishimsu", "おねがいしmす"),
            ("sumimasne", "すみmasね"),
            ("tabde", "tabで"));
    }

    [Fact]
    public static void EnglishAndAbbreviations_StayAsTyped()
    {
        TypingHarness.AssertCommitted(
            ("oknotasuku", "okのたすく"),
            ("googlede", "googleで"),
            ("kyouhamtgdesu", "きょうはmtgです"),
            ("sdakega", "sだけが"),
            ("htmlnokaisetu", "htmlのかいせつ"));
    }

    [Fact]
    public static void Issue243_BacktickBeforeEnglish_IsHalfWidth()
    {
        // Issue #243: 後ろが英語のバッククォート (Markdown のインラインコード) も ( " と同じく半角にする
        TypingHarness.AssertCommitted(
            ("kore`git status`dekakunin", "これ`git status`でかくにん"),
            ("`npm install`wojikkou", "`npm install`をじっこう"),
            ("`kakko`", "`かっこ`")); // 後ろが日本語でも半角 (#1301 から。以前は ｀)
    }

    [Fact]
    public static void LeadingSymbolBeforeEnglish_IsHalfWidth()
    {
        // Issue #1543・#1544・#1736: 語の頭の \ - / の後ろが英語でも、記号を ￥ ー ・ にしていた (￥ん・ーーexpect・・repro)。
        // 後ろが日本語 (ーーそれで・・きょう)・語の途中の - (こーひーshop)・\ + 数字 (￥1000) は今までどおり。
        // \ の後ろの英字は、英単語か 2 文字目から読めないときだけまとめて英語 (\frac)。読めるなら \ + 1 文字の後ろは日本語 (\nです)
        TypingHarness.AssertCommitted(
            ("\\n", "\\n"), ("\\t", "\\t"), ("\\frac", "\\frac"), ("\\begin", "\\begin"), ("\\1000", "￥1000"),
            ("kaigyouha\\ndesu", "かいぎょうは\\nです"), ("sorede\\tde", "それで\\tで"), ("nedanha\\1000desu", "ねだんは￥1000です"),
            ("--expect", "--expect"), ("--help", "--help"), ("-v", "-v"), ("git --amend", "git --amend"),
            ("--sorede", "ーーそれで"), ("-ta", "ーた"), ("ko-hi-shop", "こーひーshop"),
            ("/repro", "/repro"), ("/kyou", "・きょう"));
    }

    [Fact]
    public static void CamelCaseWord_AfterJapanese_SplitsOffJapanese()
    {
        TypingHarness.AssertCommitted(
            ("kyouhaGitHubni", "きょうはGitHubに"),
            ("kyouhaGitHubnipushshita", "きょうはGitHubにpushした"),
            ("camelCaseName", "camelCaseName"),         // 識別子はそのまま英字
            ("getElementById", "getElementById"),
            ("dataSetName", "dataSetName"));
    }

    [Fact]
    public static void VerbAuxiliary_AfterEnglishOrAtStart_IsNotAWord()
    {
        // Issue #1722・#1704・#1781・#1901: 英単語の後ろと入力の頭の う・れ を付属語として軽く読み、ローマ字の途中で英単語を切り出していた (get|う・hit|う・れ|pro)。
        // 日本語の語の後ろの付属語と、付属語だけを打った入力 (masu) は今までどおり。
        // getsu も 月 になってほしいが、まだ get す になる: get + する の打ちかけ (get|す = 2) が、語にならないかな 2 音 (げ|つ = 6) より軽い。
        // げつ は readings.txt (JMdict のよく使う語) に無い
        TypingHarness.AssertCommitted(
            ("getu", "げつ"), ("hituatu", "ひつあつ"), ("shunpatu", "しゅんぱつ"), ("repro", "repro"), ("diffmireba", "diffみれば"),
            ("masu", "ます"), ("tari", "たり"), ("ikou", "いこう"), ("yomou", "よもう"), ("utau", "うたう"), ("ureta", "うれた"), ("reigai", "れいがい"), ("teire", "ていれ"),
            ("getup", "getup"), ("pushsita", "pushした"));
    }

    [Fact]
    public static void RareReadings_AreWordsWithoutSplittingCommonWords()
    {
        // Issue #1784・#1761・#1764: よく使う語でない長い読み (かんれんづける・くるまどめ・ぼごわしゃ) が無く、英単語に負けていた (関連|duke)。
        // よく使う語どうしの区切り (きょうは|image) は割らない。カタカナの読みの外来語 (vitamin) は英語のまま。
        // katakana.txt と重なる読み (おねしゃす) は katakana.txt の重みのまま
        TypingHarness.AssertCommitted(
            ("kanrenduke", "かんれんづけ"), ("kurumadome", "くるまどめ"), ("bogowasha", "ぼごわしゃ"),
            ("kyouhaimagewotsukuru", "きょうはimageをつくる"), ("kyouhaimagega", "きょうはimageが"), ("kyouhainitwo", "きょうはinitを"), ("konodotwo", "このdotを"),
            ("vitamin", "vitamin"), ("paranoia", "paranoia"), ("veteran", "veteran"),
            // katakana.txt にもある読みは、katakana.txt の重みのまま
            ("oneshasu", "おねしゃす"));
    }

    [Fact]
    public static void RareReadings_IncludeShortReadings()
    {
        // Issue #2015・#2016・#2024: よく使う語でない 3〜4 文字の読み (ごびゅう・ろんぱ・おんぱ・うちどめ) が無く、後ろを英単語にしていた (ろんpa・うちdome)。
        // 日本語の後ろに打った英単語 (いとてきなbug・うちのdomain) は英語のまま。使わない語の読み (これしゃ = 此れ者) では割らない
        foreach (var (typed, expected) in new[]
        {
            ("itotekinagobyuu", "いとてきなごびゅう"), ("ronpa", "ろんぱ"), ("onpa", "おんぱ"), ("uchidome", "うちどめ"), ("ronpasuru", "ろんぱする"),
            ("itotekinabug", "いとてきなbug"), ("uchinodomain", "うちのdomain"), ("koreshasuru", "これshaする"),
            ("konocubekudasai", "このcubeください"), ("zenbutimenisuru", "ぜんぶtimeにする"),
            ("aduchimomoyamajidai", "あづちももやまじだい"), ("godaijikkoku", "ごだいじっこく"),
            ("ushiguruma", "うしぐるま"), ("akkanbee", "あっかんべえ"), ("messhiboukou", "めっしぼうこう"),
        })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, typed);
        }
    }

    [Fact]
    public static void ForeignReadings_DoNotBreakEnglishBeforeVowels()
    {
        // Issue #2029: 知らない外来語の読みが高コストで、先頭の一部を英単語 tow にしていた。英単語の候補は消さない。
        // 単位の境目で終わる語 (dot|wo) と、english.txt の語 (word|aru・word|ga) は英語のまま
        foreach (var (typed, expected) in new[]
        {
            ("towirukinnsonn", "とうぃるきんそん"), ("fanntatowirukinnsonn", "ふぁんたとうぃるきんそん"), ("towiki", "とwiki"), ("towiriamu", "とうぃりあむ"),
            ("dotwo", "dotを"), ("wordaru", "wordある"), ("wordga", "wordが"),
            ("gridiiyo", "gridいいよ"), ("swapiretai", "swapいれたい"), ("ledaru", "ledある"),
            ("gridwo", "gridを"), ("swapga", "swapが"), ("ledno", "ledの"),
        })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, typed);
        }
    }

    [Fact]
    public static void Issue2740_UnknownKatakanaWords_AreNotSplitByEnglishWords()
    {
        // Issue #2740: 辞書に無いカタカナの名前 (ブレッディ) の途中を英単語 (red・deli) にしていた。
        // 英単語 1 語 (deli)、外来語の表記に無い音を含む英単語 (nebula の ぶぁ・raguled の ぐぇ)、v の英単語 (revanced) は英語のまま
        foreach (var (typed, expected) in new[]
        {
            ("bureddeli", "ぶれっでぃ"), ("bureddhi", "ぶれっでぃ"), ("bureddexi", "ぶれっでぃ"),
            ("deli", "deli"), ("kyouhadelidetabeta", "きょうはdeliでたべた"), ("chottonebulananode", "ちょっとnebulaなので"),
            ("sugokuraguledde", "すごくraguledで"), ("revancedtsukau", "ReVancedつかう"),
        })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, typed);
        }
    }

    [Fact]
    public static void Issue2857_IchidanConditional_IsOneWord()
    {
        // Issue #2857: 一段動詞の仮定形 (みれ) が語にならず、み|れ|ば が英単語 mire + ば に負けていた
        foreach (var (typed, expected) in new[]
        {
            ("mirebaiinoka", "みればいいのか"), ("taberebaiinoka", "たべればいいのか"), ("mireba", "みれば"),
        })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, typed);
        }
    }

    [Fact]
    public static void ReportedWords_DictionaryAdditions()
    {
        // 報告された語: なんぼ (readings-extra.txt)・dynabook・ELECOM (brands.txt)
        foreach (var (typed, expected) in new[]
        {
            ("nannboattemoii", "なんぼあってもいい"), ("dynabook", "dynabook"), ("elecom", "elecom"),
        })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, typed);
        }
    }
}
