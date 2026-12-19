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

/// <summary>英語と日本語の区間分け (打っている間に英字で見せるか・かなにするか)。</summary>
public static class SegmentationTests
{
    [Fact]
    public static void Google_IsShownAsEnglish_NotGoogle_Kana()
    {
        var k = new Keyboard();
        k.Type("goog");
        Assert.Equal("goog", k.Showing, "固有名詞 (Google) の先頭と分かった時点で英字");
        k.Type("le");
        Assert.Equal("google", k.Showing, "英単語と分かった時点で英字に切り替わる (ごおｇぇ にならない)");
        k.Type("\n");
        Assert.Equal("google", k.Host.Output.Single());
    }
    [Fact]
    public static void OnlyTheEnglishWordBecomesEnglish()
    {
        // 前に日本語があっても、英単語の部分だけが英字になる。
        var cases = new Dictionary<string, string>
        {
            ["kyouhagoogle"] = "きょうはgoogle",
            ["kyouhanikonha"] = "きょうはにこんは",
            ["googlede"] = "googleで",
            ["kyouhagoogledekensaku"] = "きょうはgoogleでけんさく",
            ["githubnipush"] = "GitHubにpush",
            ["repo"] = "repo",
            ["who"] = "who",
            ["koreha"] = "これは",
        };
        foreach (var (typed, expected) in cases)
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, $"「{typed}」");
        }
    }
    [Fact]
    public static void EnglishParticle_SpaceCommitEndingWithEnglish_KeepsKana()
    {
        // 英語で終わる入力は Space で変換せずに確定する。そのときも英単語の後ろの付属語はかなのまま (python奈良github になっていた)
        var k = new Keyboard(live: true);
        k.Type("pythonnaragithub ");
        Assert.Equal("pythonならGitHub ", k.Host.Output.Single());
    }
    [Fact]
    public static void NAndSmallKanaSpellings()
    {
        var cases = new Dictionary<string, string>
        {
            ["kaxnji"] = "かんじ", ["kannji"] = "かんじ", ["kanji"] = "かんじ", // ん: n / xn / nn
            ["whotto"] = "うぉっと",
            ["ulo"] = "うぉ",
            ["uxo"] = "うぉ",
            ["xtu"] = "っ", ["ltsu"] = "っ", ["vu"] = "ゔ", ["thi"] = "てぃ",
        };
        foreach (var (typed, expected) in cases)
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, $"「{typed}」");
        }
    }
    [Fact]
    public static void EnglishWord_StaysBeforeWordStartingWithParticleKana()
    {
        // カタカナ語の読みもある英単語 (java = じゃゔぁ) の後ろで、助詞と同じかなで始まる語 (のこ・でかく) が続いても、英単語のまま
        // 2 文字の英単語 (so・ma・in・an) の後ろは日本語のまま
        foreach (var (typed, expected) in new[]
        {
            ("javanoko", "javaのこ"), ("javadekaku", "javaでかく"), ("pythonnokoto", "pythonのこと"),
            ("sodesuka", "そですか"), ("manonaka", "まのなか"), ("inochi", "いのち"), ("anone", "あのね"),
        })
        {
            var k = new Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, $"「{typed}」");
        }
        // 打っている途中に javaの から じゃゔぁのこ に変わらない
        var typing = new Keyboard();
        typing.Type("javano");
        Assert.Equal("javaの", typing.Showing);
        typing.Type("ko");
        Assert.Equal("javaのこ", typing.Showing);
    }
    [Fact]
    public static void HyphenatedEnglishWords_StayEnglish()
    {
        // えーmail、こーおp になっていた
        AssertCommitted(
            ("e-mail", "e-mail"), ("co-op", "co-op"), ("bio-break", "bio-break"), ("e-maildeokuru", "e-mailでおくる"), ("x-ray", "x-ray"), ("lo-fi", "lo-fi"), ("Lo-fi", "Lo-fi"), ("sci-fi", "sci-fi"), ("lo-fiwokiku", "lo-fiをきく"), ("r-18", "r-18"), ("sub-6", "sub-6"), ("GPT-6.7", "GPT-6.7"), ("Blu-ray", "Blu-ray"),
            ("e-to", "えーと"), ("su-pa-", "すーぱー"), ("o-bun", "おーぶん"));
    }
    /// <summary>報告された誤判定 (Issue の番号) と、同じ原因で崩れやすい入力。</summary>
    [Fact]
    public static void ReportedInputs_AreCommittedAsExpected() => AssertCommitted(
        ("Gemma4", "Gemma4"), // #404
        ("holoX", "holoX"), // #469
        ("fusion", "fusion"), // #346
        ("enumerate", "enumerate"), // #506
        ("fatigue", "fatigue"), // #536
        ("infobesity", "infobesity"), // #538
        ("whois", "whois"), // #616
        ("siri-zu", "しりーず"), // #656
        ("imaopenshita", "いまopenした"), // #669
        ("fyu", "ふゅ"), // #674
        ("guesstimation", "guesstimation"), // #683
        ("enshittification", "enshittification"), // #686
        ("Finfluencer", "Finfluencer"), // #689
        ("datamation", "datamation"), // #690
        ("adware", "adware"), // #691
        ("greedflation", "greedflation"), // #692
        ("englishtojapanesewomazeteuteru", "englishとjapaneseをまぜてうてる"), // #712
        ("binge-watch", "binge-watch"), // #724
        ("openstreetmap", "openstreetmap"), // #725
        ("malvertising", "malvertising"), // #726
        ("ad-blocker", "ad-blocker"), // #727
        ("adtech", "adtech"), // #730
        ("robonomics", "robonomics"), // #731
        ("mobisode", "mobisode"), // #732
        ("netizenry", "netizenry"), // #733
        ("tver", "tver"), // #735
        ("changesuru", "changeする"), // #411
        ("imaopenno", "いまopenの"), // #485
        ("mozcgamiteirutohaie", "mozcがみているとはいえ"), // #249
        ("DeVitode", "DeVitoで"), // #268
        ("kachiwodefinesuru", "かちをdefineする"), // #421
        ("mondaiwodefusesuru", "もんだいをdefuseする"), // #419
        ("Blu-ray", "Blu-ray"), // #435
        ("kameramotteschoolheiku", "かめらもってschoolへいく"), // 後ろの長い英単語が短い英単語に勝つ (motteschoolhe が mottes + ちょおl + へ になっていた)
        ("abctodef", "abcとdef")); // #154 英字のあいだの と は助詞 (全体を 1 つの英単語にしない)
    [Fact]
    public static void MixiStaysEnglish()
    {
        // みぃ (mi + xi)
        var k = new Keyboard();
        k.Type("mixi\n");
        Assert.Equal("mixi", k.Host.Document);

        k = new Keyboard();
        k.Type("mixi2\n");
        Assert.Equal("mixi2", k.Host.Document);

        k = new Keyboard();
        k.Type("mixidetomodachi\n");
        Assert.Equal("mixiでともだち", k.Host.Document);
    }
    [Fact]
    public static void DictionaryAdditions_ReportedWordsStayEnglish()
    {
        // #1541・#1637・#1530・#1638: IME や OS の名前がかなに割れる
        // #1615: 国名 / #1651: アーティスト名
        foreach (var word in new[] { "fcitx5", "iGPU", "iCloud", "AsahiLinux", "azooKey", "hazkey", "mozkey", "Benin", "Panama", "Tonga", "Madagascar", "picco", "nqrse",
            // #1650: CLDR の国・地域名から作った countries.txt
            // Congo - Kinshasa は、フロントを通すと Kinしゃさ になる
            "Bermuda", "Puerto Rico", "Central African Republic", "Clipperton Island", "Palestinian Territories" })
        {
            var k = new Keyboard();
            k.Type(word + "\n");
            Assert.Equal(word, k.Host.Document);
        }

        // #1607・#1557・#1556・#1487・#1625・#1389: 英字のまま打つ語
        foreach (var word in new[] { "colab", "qwen", "quickshare", "alma", "undef", "ifndef", "elifndef", "include", "pragma", "inotify" })
        {
            var k = new Keyboard();
            k.Type(word + "\n");
            Assert.Equal(word, k.Host.Document);
        }

        // 逆向き: 語の後ろに続く日本語は日本語のまま
        var follow = new Keyboard();
        follow.Type("fcitx5no\n");
        Assert.Equal("fcitx5の", follow.Host.Document);

        follow = new Keyboard();
        follow.Type("iGPUde\n");
        Assert.Equal("iGPUで", follow.Host.Document);

        // 逆向き (#1650): 国名の語に似たローマ字 (San・Jan・Rica・Togo・Oman) の日本語は日本語のまま。ローマ字として読める国名の語 (Oman) と小文字の語 (da) は国名の語に入れない
        foreach (var (typed, expected) in new[] { ("tanakasan", "たなかさん"), ("iijan", "いいじゃん"), ("rikanojugyou", "りかのじゅぎょう"), ("iranai", "いらない"), ("togo", "とご"), ("sorehada", "それはだ"), ("omanjuutabeta", "おまんじゅうたべた"), ("sannindekita", "さんにんできた"), ("janakatta", "じゃなかった") })
        {
            var k = new Keyboard();
            k.Type(typed + "\n");
            Assert.True(k.Host.Document.All(c => c >= 0x3000), $"{typed} → {k.Host.Document} (期待: {expected} のような日本語)");
        }
    }
    [Fact]
    public static void DictionaryAdditions2_ReportedWords()
    {
        // #1609: 固有名詞がかなに割れる
        var k = new Keyboard();
        k.Type("Kaggle\n");
        Assert.Equal("Kaggle", k.Host.Document);

        k = new Keyboard();
        k.Type("kaggle\n");
        Assert.Equal("kaggle", k.Host.Document);

        // 逆向き: 語の後ろに続く日本語は日本語のまま
        k = new Keyboard();
        k.Type("kaggleno\n");
        Assert.Equal("kaggleの", k.Host.Document);

        // #1390: stat の後ろに続く日本語は日本語のまま
        foreach (var word in new[] { "stat", "stats" })
        {
            var e = new Keyboard();
            e.Type(word + "\n");
            Assert.Equal(word, e.Host.Document);
        }

        k = new Keyboard();
        k.Type("statsuruno\n");
        Assert.Equal("statするの", k.Host.Document);

        // #1652・#1614・#1653・#1442: 読みが無くて英日に割れる日本語
        foreach (var (typed, expected) in new[]
        {
            ("pien", "ぴえん"),
            ("onnatsu", "おんあつ"),
            ("guguru", "ぐぐる"),
            ("himoduke", "ひもづけ"),
        })
        {
            var j = new Keyboard();
            j.Type(typed + "\n");
            Assert.Equal(expected, j.Host.Document);
        }

        // 逆向き・似た入力: 追加した読みの前後で既存の判定が変わらない
        foreach (var (typed, expected) in new[]
        {
            ("korosuzobot", "ころすぞbot"),
            ("bot", "bot"),
            ("guru", "guru"),
            ("sinbun", "しんぶん"),
        })
        {
            var r = new Keyboard();
            r.Type(typed + "\n");
            Assert.Equal(expected, r.Host.Document);
        }
    }
    [Fact]
    public static void FunaboriStaysTogetherAsJapanese()
    {
        AssertCommitted(("funabori", "ふなぼり"), ("funaborideau", "ふなぼりであう"), ("nab", "nab"));
    }
    [Fact]
    public static void SingleCapital_ThenParticle_IsSplit()
    {
        // Anisiyouka が英字のままになっていた (A にしようか)。名前 (Tanaka) は区切らない。
        AssertCommitted(("Anisiyouka", "Aにしようか"), ("Xgawakaru", "Xがわかる"), ("Tanaka", "Tanaka"));
    }
    [Fact]
    public static void DehaRemainsACompleteParticleAfterAnEnglishWord()
    {
        AssertCommitted(("dokkanoverdeha", "どっかのverでは"), ("watashideha", "わたしでは"),
            ("verdekara", "verdeから"), ("googledeha", "googleでは"));
    }
    [Fact]
    public static void ShortProperNoun_AfterJapanese_IsJapanese()
    {
        // ある程度は (aruteidoha) の doha を固有名詞 (Doha) として英字にしていた
        var k = new Keyboard();
        k.Type("aruteidoha\n");
        Assert.Equal("あるていどは", k.Host.Document);
        k = new Keyboard();
        k.Type("doha\n");
        Assert.Equal("doha", k.Host.Document, "単独なら固有名詞のまま");
    }
    [Fact]
    public static void Ambiguous_UsesBothSides()
    {
        (string? Before, string? After, string Expected)[] cases =
        [
            ("I love ", null, "sushi"),      // 前が英語
            (null, " is great", "sushi"),    // 後ろが英語
            ("I love ", " is great", "sushi"),
            ("今日は", null, "すし"),         // 前が日本語
            (null, "が好き", "すし"),         // 後ろが日本語
            (null, null, "すし"),             // 分からなければ日本語
        ];
        foreach (var (before, after, expected) in cases)
        {
            var k = new Keyboard();
            k.Host.PrecedingText = before;
            k.Host.FollowingText = after;
            k.Type("sushi");
            Assert.Equal(expected, k.Showing, $"前=「{before}」 後ろ=「{after}」");
        }
    }
    [Fact]
    public static void CapitalI_IsEnglish()
    {
        // 報告: I want の I が「い」になる。
        var k = new Keyboard();
        k.Type("I");
        Assert.Equal("I", k.Showing, "大文字 1 文字でも英語");
        k.Type(" want ");
        Assert.Equal("I want ", k.Host.Document);
    }
    [Fact]
    public static void N8n_IsKeptBeforeJapanese()
    {
        AssertCommitted(("n8n", "n8n"), ("n8nwotukau", "n8nをつかう"), ("n8nnitunagu", "n8nにつなぐ"),
            ("8nin", "8にん"));
    }
    [Fact]
    public static void DotSuffix_FileExtensionsStayEnglish()
    {
        // 報告 (#260・#254): 英語の語.拡張子 の拡張子がひらがなになる (MeltypeTip.dっl、Meltype.coんふぃg、Meltype.ご。mod)
        var cases = new Dictionary<string, string>
        {
            ["MeltypeTip.dll"] = "MeltypeTip.dll", ["Meltype.aab"] = "Meltype.aab", ["Meltype.config"] = "Meltype.config", ["Meltype.index"] = "Meltype.index",
            ["Meltype.ini"] = "Meltype.ini", ["Meltype.go.mod"] = "Meltype.go.mod", ["Meltype.abi.json"] = "Meltype.abi.json", ["Meltype.so.1"] = "Meltype.so.1",
            ["Meltype.e57"] = "Meltype.e57", ["Meltype.cargo/config.toml"] = "Meltype.cargo/config.toml", ["Meltype.db-journal"] = "Meltype.db-journal",
            // 表示で英字にした拡張子を、確定でローマ字の打ち間違いとして直さない (amr → あめ、bas → ば)
            ["Meltype.amr"] = "Meltype.amr", ["Meltype.bas"] = "Meltype.bas", ["Meltype.ann"] = "Meltype.ann",
            // issue #462: ローマ字読める語尾 (llama → っぁま) + 読めない拡張子は英字スパンとしてまとめる
            ["llama.cpp"] = "llama.cpp",
            // 長い名前の途中の助詞・ドメインの頭では分けない
            ["Meltype.gitignore"] = "Meltype.gitignore", ["Meltype.gcno"] = "Meltype.gcno", ["Meltype.automount"] = "Meltype.automount",
            // 先頭のドットファイルも英字のまま (issue #431: 。ぎちgのれ にしない)
            [".gitignore"] = ".gitignore", [".env"] = ".env", [".dll"] = ".dll", [".json"] = ".json", [".go"] = ".go",
            // 拡張子・ドメインの後ろの助詞からは日本語
            ["MeltypeTip.dllwokesu"] = "MeltypeTip.dllをけす", ["setup.exewojikkou"] = "setup.exeをじっこう", ["github.comnipush"] = "github.comにpush",
            ["CLAUDE.mdwohiraku"] = "CLAUDE.mdをひらく", ["README.mdnoyomikata"] = "README.mdのよみかた",
            ["memo.txtwohiraku"] = "memo.txtをひらく", ["main.jshakantan"] = "main.jsはかんたん",
            ["tetr.iode"] = "tetr.ioで", ["google.comdekensaku"] = "google.comでけんさく",
            // 日本語の語と同じ綴りの固有名詞 (Wakatte) のドメインは、小文字で打っても英字
            ["wakatte.tv"] = "wakatte.tv",
            ["wakatte.tvdemiru"] = "wakatte.tvでみる",
            ["wakatte."] = "わかって。",
            ["youtu.be"] = "youtu.be",
            ["youtu.bedemiru"] = "youtu.beでみる",
            ["arigatou.benkyouninarimasu"] = "ありがとう。べんきょうになります",
            // 版の番号のプレリリースの名前は英字。x.y.z でない数字の後ろの - は のばす音
            ["ver1.4.1-pre.1"] = "ver1.4.1-pre.1",
            ["v1.10.0-rc.1"] = "v1.10.0-rc.1",
            ["1.4.1-beta"] = "1.4.1-beta",
            ["ver1.4.1-pre.1wodashita"] = "ver1.4.1-pre.1をだした",
            ["1.5-desu"] = "1.5ーです",
            // 名前の後ろの日本語。決まった名前でない語 (desu) は のばす音 + 日本語
            ["ver1.4.1-prewodashita"] = "ver1.4.1-preをだした",
            ["v1.2.3-alphawotameshita"] = "v1.2.3-alphaをためした",
            ["v1.2.3-rcnitsuite"] = "v1.2.3-rcについて",
            ["v1.2.3-alpha.2wodashita"] = "v1.2.3-alpha.2をだした",
            ["v1.2.3-preview"] = "v1.2.3-preview",
            ["v1.2.3-desu"] = "v1.2.3ーです",
            // 読めない拡張子の後ろの、(助詞 +) 3 音以上の日本語の語からは日本語
            [".envfairu"] = ".envふぁいる",
            [".zshrcnosettei"] = ".zshrcのせってい",
            [".gitignorefairu"] = ".gitignoreふぁいる",
            ["MeltypeTip.dllfairu"] = "MeltypeTip.dllふぁいる",
            [".jsonwoyomu"] = ".jsonをよむ",
            // 句点の後ろの、ドメインと同じ綴りで始まる日本語 (。では・。でも)。前が長い文ほど日本語 (issue #1332)
            ["ryoukaidesu.deha"] = "りょうかいです。では",
            ["arigatougozaimasu.dehaonegaishimasu"] = "ありがとうございます。ではおねがいします",
            ["junbigadekita.dehashuppatsushiyou"] = "じゅんびができた。ではしゅっぱつしよう",
            ["kyouhaame.demo"] = "きょうはあめ。でも",
            // 句点で区切った 3 つ以上の文を、. でつないだ名前 (go.work.sum) として英字にしていた (#1923)
            ["ro-majinyuuryoku.oyayubisifuto.kananyuu"] = "ろーまじにゅうりょく。おやゆびしふと。かなにゅう",
            ["kyouha.hare.desu"] = "きょうは。はれ。です",
            ["tokyo.guide.jp"] = "tokyo.guide.jp",
            ["kore.tar.gz"] = "kore.tar.gz",
            ["Meltype.go.work.sum"] = "Meltype.go.work.sum",
            ["hoge.io"] = "hoge.io",
            ["hogehoge.io"] = "hogehoge.io",
        };
        foreach (var (typed, expected) in cases)
        {
            var k = new Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, $"「{typed}」");
        }
        // 最後までローマ字として読める語は日本語のまま (ドメインの de を英字にして deす にしていた)
        var desu = new Keyboard();
        desu.Type("Meltype.desu\n");
        Assert.True(desu.Host.Document.EndsWith("です", StringComparison.Ordinal), desu.Host.Document);
    }
    [Fact]
    public static void EmojiShortcodesAreKeptBetweenJapaneseWords()
    {
        AssertCommitted(("reibunn:pregnant_man:", "れいぶん:pregnant_man:"),
            (":saigenshinai:", ":saigenshinai:"), (":+1:arigatou", ":+1:ありがとう"));
        Assert.True(!ProtectedSpanScanner.CoversWhole("::"), "空のコロンは絵文字コードではない");
        Assert.True(!ProtectedSpanScanner.CoversWhole(":arigatou"), "片方のコロンだけでは保護しない");
        Assert.True(ProtectedSpanScanner.CoversWhole("https://example.com/:wave:"), "URL の保護を優先する");
    }
    [Fact]
    public static void CapitalizedWord_FollowedByJapanese()
    {
        // 報告: 今日はAutoIMEnotesutowosimasu が全部英字になる。大文字で始まる語の後ろの日本語は日本語にする。
        var cases = new Dictionary<string, string>
        {
            ["AutoIMEnotesuto"] = "AutoIMEのてすと", ["Githubdekaku"] = "Githubでかく", ["OKdesu"] = "OKです",
            ["Tokyo"] = "Tokyo", ["Hello"] = "Hello",
            // 報告: I don't → どん't。短縮形は英語。
            ["don't"] = "don't", ["I'm"] = "I'm",
            // 報告: TSユーザー → Tシューざー、issue → いっすえ
            ["TSyu-za-"] = "TSゆーざー", ["issue"] = "issue",
        };
        foreach (var (typed, expected) in cases)
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, $"「{typed}」");
        }
    }
    [Fact]
    public static void UnitThenKanaThenNumber_KeepsTypedOrder()
    {
        // 数字・単位・かな・数字の順に打つと、かなが後ろの数字の後ろに回っていた (100mlnomizu2 → 100ml2のみず)
        foreach (var (typed, expected) in new[] { ("100mlnomizu2", "100mlのみず2"), ("3kmhashitte5", "3kmはしって5") })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, typed);
            k.Type("\n");
            Assert.Equal(expected, k.Host.Document, typed);
        }
    }
    [Fact]
    public static void LetterThenJapanese_IsNotWholeEnglish()
    {
        // 報告: sだけが と打つと sdakega になる。
        var k = new Keyboard();
        k.Type("sdakega");
        Assert.Equal("sだけが", k.Showing);
        Assert.Equal("stackoverflow", new Func<string?>(() => { var s = new Keyboard(); s.Type("stackoverflow"); return s.Showing; })(),
            "続きもローマ字として読めない語は英単語のまま");
    }
    [Fact]
    public static void AmbiguousWord_FollowsEnglishContext()
    {
        var k = new Keyboard();
        k.Type("hello ");
        k.Type("sushi");
        Assert.Equal("sushi", k.Showing, "英語の後なら sushi は英語");
        k.Type(" ");
        Assert.Equal("hello |sushi ", string.Join("|", k.Host.Output), "英語なので Space は空白");
    }
    [Fact]
    public static void AmbiguousWord_FollowsJapaneseContext()
    {
        var k = new Keyboard();
        k.Type("kyouha\n");
        k.Type("sushi");
        Assert.Equal("すし", k.Showing, "日本語の後なら sushi は日本語");

        k = new Keyboard();
        k.Type("hello ");
        k.Type("sushiga");
        Assert.Equal("すしが", k.Showing, "英語の後でも、後ろに日本語が続けば日本語");
    }
    [Fact]
    public static void JapaneseSentences_StayJapanese()
    {
        foreach (var sentence in new[]
        {
            "watashihagakuseidesu", "ashitahaamedesu", "kyouhaiitenkidesune", "sumimasenkakuninshimasu",
            "kanojohasushigasuki", "nihongonobenkyou", "arigatougozaimasu", "kaishaniikimasu", "itsumoarigatou",
            "tomodachitoasobu", "shiryouwookurimasu", "mondaihaarimasen",
        })
        {
            var k = new Keyboard();
            k.Type(sentence + "\n"); // Enter で確定 (末尾の n も ん になる)
            Assert.True(k.Host.Output.Single().All(c => !char.IsAsciiLetter(c)), $"「{sentence}」に英字が混ざった: {k.Host.Output.Single()}");
        }
    }
    [Fact]
    public static void EnglishWords_AreShownAsEnglish()
    {
        foreach (var (word, expected) in new[] { ("github", "GitHub"), ("hello", "hello"), ("typescript", "TypeScript"), ("npm", "npm"), ("localhost", "localhost"), ("zoom", "zoom"), ("git", "git"), ("test", "test"), ("iphone", "iPhone"), ("stackoverflow", "stackoverflow") })
        {
            var k = new Keyboard();
            k.Type(word);
            Assert.Equal(expected, k.Showing, $"「{word}」");
        }
    }
    [Fact]
    public static void JapaneseWords_AreShownAsKana()
    {
        var expected = new Dictionary<string, string>
        {
            ["watashi"] = "わたし", ["arigatou"] = "ありがとう", ["kana"] = "かな", ["sushi"] = "すし", ["tesuto"] = "てすと",
            // 打ちかけの n は、確定される形 (ん) で見せる
            ["make"] = "まけ", ["ra-men"] = "らーめん", ["nihon"] = "にほん", ["konnichiwq"] = "こんいちwq", ["tanni"] = "たんい",
        };
        foreach (var (typed, kana) in expected)
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(kana, k.Showing, $"「{typed}」");
        }
    }
    [Fact]
    public static void Capitalized_IsEnglish()
    {
        var k = new Keyboard();
        k.Type("Tokyo");
        Assert.Equal("Tokyo", k.Showing);
    }
    [Fact]
    public static void EnglishVerb_PlusSuru()
    {
        // Twitter の報告: 「commitしてpushして」が こっみつぃてぷっして になる
        // (英単語の最後の t + s が つ になる / 末尾の pushsite は site も英単語なので全部英字になる)
        AssertCommitted(
            ("commitsitepushsite", "commitしてpushして"),
            ("commitsuru", "commitする"),
            ("commitsitekara", "commitしてから"),
            ("pushsite", "pushして"),
            ("gitpushsite", "gitpushして"),
            // #886: 知らない短い英字 (dl) + する の活用も、英字 + して (全体が英字の dlshite になっていた)
            ("dlshite", "dlして"),
            ("dlsuru", "dlする"),
            ("website", "website"),
            ("websitewomiru", "websiteをみる"),
            ("tetsudou", "てつどう"),
            // #422: declutter が辞書に無いと、助詞 de + clutter に割れて「むだをでclutterする」になる
            ("mudawodecluttersuru", "むだをdeclutterする"));
    }
    [Fact]
    public static void DLsite_IsVerbOnlyAfterJapanese()
    {
        // #886: dl + して は shite と打てば dlして。dlsite はサイト名 (DLsite) のまま。
        foreach (var (before, typed, expected) in new[]
        {
            ("ファイルを", "dlshite", "ファイルをdlして"),
            ("", "fairuwodlshite", "ふぁいるをdlして"),
            ("", "DLshite", "DLして"),
            ("", "dlsite", "DLsite"),
            ("", "dlsitede", "DLsiteで"),
            ("", "dlsitenokaiin", "DLsiteのかいいん"),
        })
        {
            var k = new Keyboard();
            if (before.Length > 0) k.Host.PrecedingText = before;
            k.Type(typed + "\n");
            Assert.Equal(expected, before + k.Host.Document, typed);
        }
    }
    [Fact]
    public static void EnglishVerb_PlusSuru_PendingConsonantIsShownOnce()
    {
        // 英単語 + する の活用の打ちかけの子音が 2 回出ていた (googleしまss)。Space で変換する読みも同じ
        foreach (var (typed, expected, converted) in new[]
        {
            ("googleshimasen", "googleしません", "googleしません"),
        })
        {
            var k = new Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, typed);
            k.Type(" ");
            Assert.Equal(converted, k.Showing, typed + " (Space)");
        }
    }

    // #887
    [Fact]
    public static void ExeStaysEnglish()
    {
        // xe (ぇ) の小書きの綴りで最後まで読めても、拡張子の exe は英字のまま (えぇ になっていた)
        var k = new Keyboard();
        k.Type("exe");
        Assert.Equal("exe", k.Showing, "exe は英字のまま");
    }

    // #835
    [Fact]
    public static void DocsSlashStaysEnglish()
    {
        var k = new Keyboard();
        k.Type("docs/");
        Assert.Equal("docs/", k.Showing, "docs/ は英字のまま");
    }

    // #674
    [Fact]
    public static void ExtendedYoonSpellings()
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

    // #2417
    [Fact]
    public static void PendingSplitAcrossSegmentsIsNotDoubled()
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

    // #537
    [Fact]
    public static void ProcrasticleStaysEnglish()
    {
        var k = new Keyboard();
        k.Type("procrasticle");
        Assert.Equal("procrasticle", k.Showing);
        k.Type("\n");
        Assert.Equal("procrasticle", k.Host.Document);
    }

    [Fact]
    public static void BoundPrefixKeepsParticleSyllable()
    {
        // #2037: 接頭辞の直後や途中の 1 音 (he・ni・ga) を、英字に挟まれた付属語 (Kilo|へ|arts・Om|に|sphere) として読んでいた
        AssertCommitted(("Omnisphere", "Omnisphere"), ("Kilohearts", "Kilohearts"), ("kilohearts", "kilohearts"), ("KiloheartsEssentials", "KiloheartsEssentials"),
            ("Nanodevice", "Nanodevice"), ("Megadrive", "Megadrive"), ("Spectrasonics", "Spectrasonics"), ("Prograschicle", "Prograschicle"),
            ("Kontakt", "Kontakt"), ("Fabfilter", "Fabfilter"),
            // 接頭辞でない語と知らない名前の後ろの付属語は残す
            ("githubdevote", "GitHubでvote"), ("githubnipush", "GitHubにpush"), ("Githubnipush", "Githubにpush"), ("mainnisharesite", "mainにshareして"),
            ("exceltoppt", "excelとppt"), ("rdstoredshift", "rdsとredshift"), ("dottonet", "dotとnet"), ("Xnopost", "Xのpost"),
            ("Kontakttolibrary", "Kontaktとlibrary"), ("Fabfilternoplugin", "Fabfilterのplugin"), ("Kiloheartsnoplugin", "Kiloheartsのplugin"),
            ("Omnispherenopreset", "Omnisphereのpreset"));
        // ShaperBox・Waveshaper (S|は|per・Waves|は|per) は接頭辞を含まないので、main と同じく割れる
    }

    // #2208・#1483
    [Fact]
    public static void NasalAndTeruAfterNounDoNotSplitEnglish()
    {
        // ん・てる は活用しない語の後ろに付かないので、ローマ字として読める英単語 (main) を まい|ん・まい|のち|てる に割らない
        AssertCommitted(("mainkannsuu", "mainかんすう"), ("mainochiteru", "mainおちてる"), ("masterochita", "masterおちた"),
            ("maintabeta", "mainたべた"), ("renderkannsuu", "renderかんすう"));
        // 逆向き: 活用した形の後ろの ん・てる と、英単語にならない日本語はそのまま
        AssertCommitted(("mainichi", "まいにち"), ("maikin", "まいきん"), ("tabeteru", "たべてる"), ("yatteru", "やってる"),
            ("tabechau", "たべちゃう"), ("ikan", "いかん"), ("wakaran", "わからん"), ("ikunda", "いくんだ"), ("jan", "じゃん"), ("adon", "あどん"),
            ("mainkurafuto", "まいんくらふと"), ("mainsui-pa-", "まいんすいーぱー"), ("maindo", "まいんど"));
    }

    [Fact]
    public static void AptAndRpmSubcommandsStayEnglish()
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

    // #1132
    [Fact]
    public static void ShortEnglishThenJapanese()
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

    // #1132
    [Fact]
    public static void ShortEnglishThenPendingJapanese()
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

    // #1132
    [Fact]
    public static void ReadableEnglishAfterShortPrefix()
    {
        // pro + なて と読めても、pronate は英単語の一覧にあるので英字のまま
        var k = new Keyboard();
        k.Type("pronate");
        Assert.Equal("pronate", k.Showing);
        k.Type("\n");
        Assert.Equal("pronate", k.Host.Document);
    }

    // #821
    [Fact]
    public static void LongJapaneseWithTwoCamelCaseNames()
    {
        var k = new Keyboard();
        k.Type("korewoiPhonedesatueisi,YouTubeniappuro-dosiyou");
        Assert.Equal("これをiPhoneでさつえいし、YouTubeにあっぷろーどしよう", k.Showing, "iPhone と YouTube を含む長い文も日本語");
    }

    // #822・#826
    [Fact]
    public static void AutoclickerAndExtStayEnglish()
    {
        var k = new Keyboard();
        k.Type("autoclicker");
        Assert.Equal("autoclicker", k.Showing, "autoclicker は英字");
        var e = new Keyboard();
        e.Type("ext");
        Assert.Equal("ext", e.Showing, "ext は英字");
    }

    // #535
    [Fact]
    public static void OverchoiceStaysEnglish()
    {
        var k = new Keyboard(live: true);
        k.Type("overchoice\n");
        Assert.Equal("overchoice", k.Host.Document);
    }

    [Fact]
    public static void TechnicalWordBeforeSuru_StaysEnglish()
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

    [Fact]
    public static void AbbreviationBeforeParticle_StaysEnglish()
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

    [Fact]
    public static void EnglishWordInsideJapaneseWord_IsNotSplitOut()
    {
        // Issue #407: ついでに の途中の ide を英単語にしない。見出しが先頭の ideにfetch は英字のまま。
        AssertCommitted(
            ("tuidenifetch upstream", "ついでにfetch upstream"),
            ("idenifetch", "ideにfetch"));
    }

    [Fact]
    public static void EnglishWordReadAsJapaneseWithTheNextSyllable_IsJapanese()
    {
        // Issue #885: suit は英単語だが、t + yo を ちょ と読むと すいちょく (垂直) になるので、全体を日本語にする。
        // 英単語の後ろの助詞 (githubya → githubや) と、日本語の読みにならない英単語 + yo (editよ) は今までどおり英字を残す。
        AssertCommitted(
            ("suityoku", "すいちょく"),
            ("githubya", "GitHubや"),
            ("edityo", "editよ"));
        var text = new Conversion.CompositionTextState();
        var env = TestSupport.Env(Detection.CompositionDetector.CreateDefault());
        foreach (var c in "suityoku") text = text.Append(c);
        Assert.Equal("JA:suityoku", string.Join(" | ", TypedText.Of(text, env).Segments().Select(s => (s.IsEnglish ? "EN:" : "JA:") + s.Raw)));
    }

    /// <summary>打って Enter で確定した文字 (変換エンジンを使わないので、日本語はかなのまま) を比べる。</summary>
    private static void CheckEnterCommits(params (string Typed, string Expected)[] cases)
    {
        foreach (var (typed, expected) in cases)
        {
            var k = new Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, typed);
        }
    }


    [Fact]
    public static void Dictionary_EnglishWords()
    {
        // english.txt (metadata・mega・pre・eq)・propernouns.txt (America・American・Megatrends・iZotope・Neovide)
        CheckEnterCommits(("metadata", "metadata"), ("Metadata", "Metadata"), ("american megatrends", "american megatrends"),
            ("sasuganipredasu", "さすがにpreだす"), ("eqgatyottonigate", "eqがちょっとにがて"), ("iZotope", "iZotope"), ("neovide", "neovide"),
            // 似た綴りの日本語は今までどおり
            ("amerikanijyuusyo", "あめりかにじゅうしょ"), ("megane", "めがね"));
    }


    [Fact]
    public static void Dictionary_JapaneseWords()
    {
        // 語の辞書の語 (general.txt の パッチ・一目惚れ)。pat + ち・ひとめ + bore にしない
        CheckEnterCommits(("patti", "ぱっち"), ("hitomebore", "ひとめぼれ"));
        // 語の辞書の語 (general.txt の トグる・ビルド・マージ・ありゃ・磐越・ラプラタ・犬神家)。と + guru・びる + doha・ar + や にしない
        CheckEnterCommits(("toguru", "とぐる"), ("birudoha", "びるどは"), ("datte.ma-ji", "だって。まーじ"), ("arya", "ありゃ"), ("bannetu", "ばんえつ"),
            ("rapuratagawa", "らぷらたがわ"), ("inugamikenoitizoku", "いぬがみけのいちぞく"));
        // 語の辞書の語 (general.txt の 地学)。chi + がく にしない。英単語の chi は今までどおり
        CheckEnterCommits(("chigaku", "ちがく"), ("chigakunobenkyou", "ちがくのべんきょう"), ("chi", "chi"), ("chi squared", "chi squared"), ("chiwotukau", "chiをつかう"));
        // どっとえ (ドット絵) を 1 語にする: dot + とえ にしない (issue #2390)。辞書の語でない同じ形 (cut + として・bot + とえ) は今までどおり
        CheckEnterCommits(("dottoe", "どっとえ"), ("dottoha", "どっとは"), ("cuttosite", "cutとして"), ("cuttosuru", "cutとする"), ("bottoe", "botとえ"),
            ("bottomo", "botとも"), ("dottonet", "dotとnet"));
    }


    [Fact]
    public static void Dictionary_WordDictionaryReadings()
    {
        // 分野の辞書の読み (domain-names.txt の いたくらひでのり・えがみあやの)。hide・mia を英語にしない
        CheckEnterCommits(("itakurahidenori", "いたくらひでのり"), ("egamiayano", "えがみあやの"), ("kinouhagazounoharidukewositta", "きのうはがぞうのはりづけをしった"),
            // 分野の辞書の読みは重い日本語の語なので、英単語は今までどおり (she を しぇ・babe を ばべ にしない)
            ("she", "she"), ("babe", "babe"), ("awaken", "awaken"),
            // 絵文字の読みは入れない (omen を おめん・pain を ぱいん にしない)
            ("omen", "omen"), ("pain", "pain"));
    }


    [Fact]
    public static void Dictionary_WordDictionarySpellings()
    {
        // 語の辞書の 5 文字以上の綴り (ebitda・unicef・isofix)
        CheckEnterCommits(("ebitda", "ebitda"), ("unicef", "unicef"), ("isofix", "isofix"),
            // 4 文字以下の綴り (mino・min) は入れない。日本語は今までどおり
            ("minoseki", "みのせき"), ("minnnaniaitai", "みんなにあいたい"));
    }


    [Fact]
    public static void Dictionary_EnglishWordsOfIssue2389()
    {
        // english.txt (assignee・sideload・linpeas・ver)・propernouns.txt (Mergify・Antigravity・Obsidian・KonomiTV)
        CheckEnterCommits(("assignee", "assignee"), ("mergify", "mergify"), ("sideload", "sideload"), ("antigravity", "antigravity"), ("linpeas", "linpeas"),
            ("obsidian", "obsidian"), ("konomitv", "KonomiTV"), ("verageru", "verあげる"));
    }


    [Fact]
    public static void Inflections_AreJapaneseBeforeEnglishLookalikes()
    {
        // 命令形 (みろ) と音便の て 形 (まって) は 1 語: miro・matte の英単語にしない (issue #2261・#1985)
        CheckEnterCommits(("nonbirimiroyo", "のんびりみろよ"), ("tunagarumademattekara", "つながるまでまってから"), ("tabero", "たべろ"), ("yondekara", "よんでから"),
            ("korewomiro", "これをみろ"), ("mattehosii", "まってほしい"), ("mitemite", "みてみて"),
            // 逆向き: 英文の中の matte は英字のまま
            ("matte finish", "matte finish"), ("the matte", "the matte"));
        // 後ろに活用の続きが要る形 (させ・してい) の後ろは英単語にしない (issue #2065・#2206)。英単語の後ろの させ は今までどおり
        CheckEnterCommits(("sasetaken", "させたけん"), ("setteisiteirundakedo", "せっていしているんだけど"), ("githubnipushsaseta", "GitHubにpushさせた"),
            ("pushsaseta", "pushさせた"), ("tabesasete", "たべさせて"), ("githubdeha", "GitHubでは"));
    }


    [Fact]
    public static void Sokuon_BeforeVoicedKanaIsEnglishConsonant()
    {
        // 語の境目の っ の後ろに濁音は来ないので、bug + が (ぶっ + が にしない: issue #1791)。1 語の外来語 (ばっぐ) は今までどおり
        CheckEnterCommits(("bugga", "bugが"), ("bugwo", "bugを"), ("baggu", "ばっぐ"),
            // 逆向き: っ の後ろが清音なら日本語の語 (ぶっかける)、1 語の外来語の濁音 (べっど) も日本語
            ("bukkakeru", "ぶっかける"), ("buttobasu", "ぶっとばす"), ("beddode", "べっどで"), ("jobga", "jobが"),
            // 読みが辞書に無い外来語の途中の っ + 付属語でない語 (せっど・ぶっぢずむ) と、辞書の外来語 (ぶっだ) は日本語
            ("seddo", "せっど"), ("buddizumu", "ぶっぢずむ"), ("budda", "ぶっだ"));
    }


    [Fact]
    public static void Digits_InsideJapaneseAreNotNumeronyms()
    {
        // 前の語の続きの母音 + 数字 + かな (mou|1|tu・dai|1|dan) は日本語 (issue #1718・#2379)。辞書の略語 (i18n・e2e・k8s) は英字
        CheckEnterCommits(("mou1tu", "もう1つ"), ("dai1dan", "だい1だん"), ("i18n", "i18n"), ("e2e", "e2e"), ("k8s", "k8s"),
            ("a11y", "a11y"), ("h2o", "h2o"), ("l10n", "l10n"),
            // 辞書の略語の後ろの日本語は、略語の直後で区切る (n8n|で)
            ("n8nde", "n8nで"), ("k8sde", "k8sで"), ("i18nnotaiou", "i18nのたいおう"), ("e2etesuto", "e2eてすと"));
    }


    [Fact]
    public static void Hyphen_IsLongVowelBeforeReadableWords()
    {
        // re- の後ろがローマ字として読めるよく使う英単語 (toga) だけなら、- は長音 (issue #1841)。辞書の英単語 (re-make・e-mail) は英字
        CheckEnterCommits(("re-toga", "れーとが"), ("re-make", "re-make"), ("e-mail", "e-mail"),
            ("re-do", "re-do"), ("co-op", "co-op"), ("x-ray", "x-ray"));
    }


    [Fact]
    public static void HexColor_StaysAsTyped()
    {
        // 数字を含む 16 進の色は英字のまま (issue #2383)。英字だけ (#cafe) は今までどおり
        CheckEnterCommits(("#30b0e8", "#30b0e8"), ("#cafe", "#cafe"), ("#abc1", "#abc1"),
            // 数字だけ・数字の後ろに英字だけが続くものは Issue の番号 (+ 日本語)
            ("#1234", "#1234"), ("#2392de", "#2392で"), ("#12de", "#12で"));
    }


    [Fact]
    public static void TechnicalWordsMissingFromScowl_AreEnglish()
    {
        // SCOWL の一覧に無い技術用語 (app・cron・ops・addon・infra・wiki) は英単語 (issue #2526)
        CheckEnterCommits(("appswo", "appsを"), ("appga", "appが"), ("kyouhaappwotukau", "きょうはappをつかう"), ("cronwo", "cronを"), ("opswo", "opsを"),
            ("addonswo", "addonsを"), ("infranikansuru", "infraにかんする"), ("sorehawikininotteru", "それはwikiにのってる"),
            // 逆向き: 綴りの似たかなの語は今までどおり
            ("appuru", "あっぷる"), ("kappa", "かっぱ"), ("appare", "あっぱれ"), ("appaku", "あっぱく"), ("kuron", "くろん"),
            ("oppusu", "おっぷす"), ("adon", "あどん"), ("inhura", "いんふら"), ("uiki", "ういき"));
    }
}
