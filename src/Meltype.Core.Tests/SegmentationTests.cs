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
    public static void ReadableEnglishWords_DoNotSwallowJapanese()
    {
        // 英単語と同じ綴りの日本語 (mite = 見て、kite = 来て) が、英単語の辞書・よく使う英単語の一覧の語より日本語として読まれる
        var cases = new Dictionary<string, string>
        {
            ["mitemite"] = "みてみて",
            ["mitekudasai"] = "みてください",
            ["kitekudasai"] = "きてください",
            ["kitemo"] = "きても",
            ["kitekara"] = "きてから",
            ["mitemiru"] = "みてみる",
            ["kitekure"] = "きてくれ",
            ["here"] = "here",
            ["hero"] = "hero",
            ["I fly a kite"] = "I fly a kite",
            // て の縮まった ちゃ (kit + や にしない)。英単語の後ろの や は英語のまま
            ["kitya"] = "きちゃ",
            ["kityatta"] = "きちゃった",
            ["mityatta"] = "みちゃった",
            ["catya"] = "catや",
            ["robotya"] = "robotや",
        };
        foreach (var (typed, expected) in cases)
        {
            var k = new Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, $"「{typed}」");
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
    public static void DictionaryAdditions3_ReportedWords()
    {
        // #1696・#499: 固有名詞がかなに割れる
        foreach (var (typed, expected) in new[]
        {
            ("pixiv", "pixiv"),
            ("sbisinnseiginnkou", "sbiしんせいぎんこう"),
        })
        {
            var e = new Keyboard();
            e.Type(typed + "\n");
            Assert.Equal(expected, e.Host.Document);
        }

        // 固有名詞の後ろに続く日本語は日本語のまま
        foreach (var (typed, expected) in new[]
        {
            ("pixivno", "pixivの"),
            ("sbini", "sbiに"),
        })
        {
            var e = new Keyboard();
            e.Type(typed + "\n");
            Assert.Equal(expected, e.Host.Document);
        }

        // #1456・#1491: 読みが無くて英日に割れる日本語 (確定はかな。変換は変換エンジンに任せる)
        foreach (var (typed, expected) in new[]
        {
            ("supika", "すぴか"),
            ("kennpa", "けんぱ"),
        })
        {
            var j = new Keyboard();
            j.Type(typed + "\n");
            Assert.Equal(expected, j.Host.Document);
        }

        // #365 の語句は BuiltInPhrases_AreSplitOut で確かめる
        // (語句の表面は変換エンジンが出すので、打鍵の確定では読みのままになる)

        // 副作用の開示: kenpachi は main では けんpachi と確定していたものが、
        // けんぱ の追加で けんぱち に変わる (元々壊れていた入力。PR 本文に記載)
        foreach (var (typed, expected) in new[]
        {
            ("kenpachi", "けんぱち"),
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
    public static void ReadableToolNames_StayEnglish()
    {
        // 報告 (#301 / #457): おぺんこで・tむx に割れず、ツール名のまま英字にする
        // discode は固有名詞でないので discoで (#145 メンテナー判断)
        var cases = new Dictionary<string, string>
        {
            ["discode"] = "discoで",
            ["opencode"] = "opencode",
            ["tmux"] = "tmux",
        };
        foreach (var (typed, expected) in cases)
        {
            var k = new Keyboard();
            k.Type(typed + "\n");
            Assert.Equal(expected, k.Host.Document, $"「{typed}」");
        }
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
    public static void EnglishSlangAndToolNames_StayInLatinLetters()
    {
        var words = new[]
        {
            "fuck", "fucking", "fucked", "fucker", "fuckers", "motherfucker", "shits", "shitty", "shitting", "bullshit",
            "asshole", "assholes", "cunt", "bastard", "piss", "pissed", "slut", "whore", "dick", "cock", "pussy", "douchebag", "scumbag",
            "wtf", "stfu", "gtfo", "lmao", "lmfao", "rofl", "omfg", "ikr", "imho", "smh", "irl", "ngl", "tbh", "idk",
            "bruh", "noob", "noobs", "nerf", "nerfed", "goat", "sus", "af",
            "hyprland", "wayland", "devin", "Zenzai", "mergify", "sideload", "assignee", "kitty",
        };
        AssertCommitted([.. words.Select(word => (word, word))]);
        AssertCommitted(("cachyos", "CachyOS"), ("nixos", "NixOS"), ("majidefuck", "まじでfuck"));
    }

    [Fact]
    public static void EnglishDictionaryAdditions_KeepJapaneseReadings() => AssertCommitted(
        ("shita", "した"), ("ashitaha", "あしたは"), ("shitara", "したら"), ("fuku", "ふく"), ("fukka", "ふっか"),
        ("issune", "いっすね"), ("zenzen", "ぜんぜん"), ("kamo", "かも"), ("zenzaiwotaberu", "ぜんざいをたべる"),
        ("afoo", "あふぉお"), ("afureta", "あふれた"), ("imo", "いも"),
        ("susume", "すすめ"), ("kitte", "きって"), ("kittiya", "きっちや"), ("cudasai", "ください"),
        ("shitmeasu", "してます"));

    [Fact]
    public static void EnglishWordsBeforeKana_AreNotCorrectedAsTypos() => AssertCommitted(
        ("napshita", "napした"), ("capsuru", "capする"), ("hugshita", "hugした"),
        ("idolmade", "idolまで"), ("raidmade", "raidまで"), ("maidkudasai", "maidください"),
        ("dieddesu", "diedです"), ("diessuru", "diesする"), ("diestai", "diesたい"));

    [Fact]
    public static void EnglishDictionaryAdditions_KeepJapaneseSokuon() => AssertCommitted(
        ("shittori", "しっとり"), ("shittorishita", "しっとりした"), ("shittosuru", "しっとする"),
        ("shittoga", "しっとが"), ("shitto", "しっと"), ("shittai", "しったい"),
        ("shitty", "shitty"), ("shitting", "shitting"));

    [Fact]
    public static void EnglishPredictions_ExcludeOffensiveDictionaryAdditions()
    {
        Assert.True(!Predictor.PredictEnglish("nigg").Contains("niggers"), "nigg");
        Assert.True(!Predictor.PredictEnglish("wetb").Any(word => word.StartsWith("wetback", StringComparison.Ordinal)), "wetb");
        Assert.True(Predictor.PredictEnglish("decis").Contains("decision"), "decis");
    }

    [Fact]
    public static void ToolNames_AppearInKanaConversionCandidates()
    {
        foreach (var (typed, name) in new[]
        {
            ("haipa-rando", "Hyprland"), ("weirando", "Wayland"), ("kyatti-o-esu", "CachyOS"), ("nikkusuo-esu", "NixOS"),
            ("dhi-pushi-ku", "DeepSeek"), ("ko-dekkusu", "Codex"), ("debin", "Devin"), ("zenzai", "Zenzai"),
        })
        {
            var k = new Keyboard();
            k.Type(typed + " ");
            Assert.True(k.Host.View!.Candidates.Contains(name), typed);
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
}
