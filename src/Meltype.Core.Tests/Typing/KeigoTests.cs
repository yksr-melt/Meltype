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

/// <summary>敬語モード (文節リライト層の敬語の規則)。</summary>
public static class KeigoTests
{
    [Fact]
    public static void Keigo_IsOfferedAfterEngineCandidates()
    {
        // #352: よく使う動詞の尊敬語・謙譲語も候補に出す。最初の候補 (変換エンジンの結果) は変えず、カタカナ (変換エンジンのほかの候補の後ろ) より前に出す
        foreach (var (keys, keigo, katakana) in new[] { ("iu ", "おっしゃる", "イウ"), ("iku ", "伺う", "イク"), ("taberu ", "召し上がる", "タベル"), ("miru ", "拝見する", "ミル"), ("suru ", "いたす", "スル") })
        {
            var k = new Keyboard();
            k.Type(keys);
            var candidates = k.Host.View!.Candidates.ToList();
            Assert.True(candidates.Contains(keigo), keys + ": " + string.Join(" ", candidates));
            Assert.True(candidates[0] != keigo, keys + ": 最初の候補は変えない");
            Assert.True(candidates.IndexOf(keigo) < candidates.IndexOf(katakana), keys + ": " + string.Join(" ", candidates));
        }
    }
    [Fact]
    public static void Keigo_IsOfferedOnlyWhenTheWholeInputIsTheVerb()
    {
        // 敬語の候補はユーティリティ変換で、入力の全体が言い切りの形の読みのときだけ出す。
        // 助詞の付いた読み (いうと) と、文の中の文節 (せんせいが|いう の いう) では出さない
        var k = new Keyboard();
        k.Type("iuto ");
        Assert.True(!k.Host.View!.Candidates.Any(c => c.StartsWith("おっしゃる", StringComparison.Ordinal)), string.Join(" ", k.Host.View.Candidates));
        k = new Keyboard(converter: new SentenceConverter());
        k.Type("senseigaiu ");
        k.Press(VirtualKeys.Right);
        Assert.Equal("言う", k.Host.View!.Clauses![1]);
        Assert.True(!k.Host.View.Candidates.Contains("おっしゃる"), string.Join(" ", k.Host.View.Candidates));
    }

    [Fact]
    public static void Keigo_ComesRightAfterTheFirstCandidate()
    {
        // 敬語の候補は最初の候補の後ろ、変換エンジンのほかの候補の前に並ぶ (変換エンジンの候補の一覧は数十件ある)。最初の候補がかな (いう) でも同じ
        var k = new Keyboard(moreCandidates: reading => reading == "いう" ? ["言う", "云う"] : []);
        k.Type("iu ");
        Assert.Equal("いう おっしゃる 申す 申し上げる 言う 云う", string.Join(" ", k.Host.View!.Candidates.Take(6)));
    }

    private sealed class SentenceConverter : TestConverter
    {
        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) =>
            hiragana == "せんせいがいう" ? [new("せんせいが", "先生が"), new("いう", "言う")] : null;
    }

    /// <summary>敬語モードの書き換えの規則を、変換エンジンが返した文節の並びに当てる。</summary>
    private static List<Clause> Keigo(IReadOnlyList<Clause> clauses, string? before = null) =>
        EngineClauses.RewriteConverted(clauses, new Meltype.Rewriting.ConvertedContext(before ?? "", Keigo: true));
    [Fact]
    public static void KeigoMode_IdiomRewrittenAgain_KeepsTheIdiomAsACandidate()
    {
        // 定型句でまとめた形 (伺います) をさらに書き換えても (まいります)、まとめた形を候補に残し、どちらも学習しない
        var clauses = Keigo([new Clause.Japanese("て", ["て"]), new Clause.Japanese("いき", ["行き"]), new Clause.Japanese("ます", ["ます"])]);
        var merged = clauses.Single(c => c.Built.Contains("伺います"));
        Assert.Equal("まいります|伺います|行きます", string.Join("|", merged.Built));
        Assert.True(merged.NotLearned.SetEquals(["まいります", "伺います"]), string.Join(",", merged.NotLearned));
    }
    [Fact]
    public static void KeigoMode_RewrittenClauseKeepsItsBoundaries()
    {
        // 書き換えた文節 (敬語) は 1 つのまとまりで、Shift+←→ で区切りを動かして読み直さない (元に戻すのは候補から)
        foreach (var key in new[] { VirtualKeys.Left, VirtualKeys.Right })
        {
            var k = new Keyboard() { KeigoMode = true };
            k.Type("ryoukai ");
            k.TypeKeys((key, true));
            Assert.Equal("承知いたしました", k.Showing, $"Shift+{(key == VirtualKeys.Left ? "←" : "→")} でも書き換えたまま");
            k.Type("\n");
            Assert.Equal("承知いたしました", k.Host.Document);
        }
    }
    /// <summary>りょうかい を 了解、きょうはいく を 今日は|行く に変換する変換エンジン。</summary>
    private static SplitConverter Ryoukai() => new(new()
    {
        ["りょうかい"] = [new("りょうかい", "了解")],
        ["きょうはいく"] = [new("きょうは", "今日は"), new("いく", "行く")],
    });
    [Fact]
    public static void KeigoMode_RewrittenClauseKeepsItsForm_ForClauseKeys()
    {
        // 設定「変換中の F6〜F10 は選んだ文節だけ」「変換中の Esc は選んだ文節だけをかなに戻す」でも、書き換えた文節の形は変えない
        foreach (var key in new[] { VirtualKeys.F6, VirtualKeys.F7, VirtualKeys.F10, VirtualKeys.Escape })
        {
            var k = new Keyboard(converter: Ryoukai()) { KeigoMode = true, FunctionKeysAffectSelectedClause = true, EscRevertsSelectedClause = true };
            k.Type("kyouhaiku ");
            var before = k.Showing ?? "";
            Assert.True(before.EndsWith("伺います", StringComparison.Ordinal), before);
            k.Press(VirtualKeys.Right);
            k.Press(key);
            Assert.Equal(before, k.Showing, $"{key} でも書き換えたまま");
        }
    }
    [Fact]
    public static void KeigoMode_StatedSubject_IsNotARequestAndNotRespectful()
    {
        // 「名詞 + が」がすぐ前にあれば、「〜て」は依頼ではなく状況の説明で、「した？」「する？」は相手の動作ではない
        foreach (var (subject, predicate, expected) in new[]
        {
            (("えらーが", "エラーが"), ("でて", "出て"), "エラーが出て"),
            (("さーばーが", "サーバーが"), ("ていしして", "停止して"), "サーバーが停止して"),
            (("でんしゃが", "電車が"), ("とまって", "止まって"), "電車が止まって"),
            (("びるどが", "ビルドが"), ("かんりょうした？", "完了した？"), "ビルドが完了しましたでしょうか？"),
            (("てすとが", "テストが"), ("せいこうする？", "成功する？"), "テストが成功しますでしょうか？"),
            // 依頼・相手への質問は今までどおり
            (("でんわに", "電話に"), ("でて", "出て"), "電話に出てください"),
            (("おてすうですが", "お手数ですが"), ("おくって", "送って"), "お手数をおかけいたしますがお送りください"),
            (("すみませんが", "すみませんが"), ("とめて", "止めて"), "申し訳ございませんが止めてください"),
            (("せっていを", "設定を"), ("へんこうした？", "変更した？"), "設定を変更されましたでしょうか？"),
        })
        {
            var clauses = Keigo([new Clause.Japanese(subject.Item1, [subject.Item2]), new Clause.Japanese(predicate.Item1, [predicate.Item2])]);
            Assert.Equal(expected, string.Concat(clauses.Select(c => c.First)));
        }
        // 主語をもう確定していても同じ
        Assert.Equal("落ちて", Keigo([new Clause.Japanese("おちて", ["落ちて"])], before: "サーバーが")[0].First);
        Assert.Equal("出て", Keigo([new Clause.Japanese("でて", ["出て"])], before: "エラーが")[0].First);
    }
    [Fact]
    public static void KeigoMode_RealtimeConversion()
    {
        foreach (var (typed, expected) in new[]
        {
            ("ryoukai", "承知いたしました"),
            ("arigatou", "ありがとうございます"),
            ("sumimasen", "申し訳ございません"),
            ("kyouhaiku", "本日は伺います"),
            ("sakkiokutta", "先ほどお送りいたしました"),
            ("ohayo", "おはようございます"),
            ("makasete", "お任せください"),
            ("osakini", "お先に失礼いたします"),
            ("daijoubudesu", "問題ございません"),
            ("susunda", "進みました"),
            ("ryoukai.", "承知いたしました。"),
            ("ryoukai,", "承知いたしました、"),
            ("ryoukai!", "承知いたしました！"),
            ("kyouhaiku.", "本日は伺います。"),
            ("kyouhaiku!", "本日は伺います！"),
            ("kyouhaiku?", "本日は行かれますでしょうか？"),
            ("daijoubu?", "問題ございませんでしょうか？"),
            ("arigatou!", "ありがとうございます！"),
            ("oshiete!", "ご教示ください！"),
        })
        {
            var k = new Keyboard(live: true) { KeigoMode = true };
            k.Type(typed);
            Assert.Equal(expected, k.Showing, $"ライブ変換: {typed}");
            Assert.True(k.Host.View?.ContextHint?.StartsWith("リアルタイム敬語変換 ON", StringComparison.Ordinal) == true, "入力中にリアルタイム敬語変換 ON を表示");
            k.Type("\n");
            Assert.Equal(expected, k.Host.Document, $"確定: {typed}");
        }

        // 二重敬語・疑問文の精度確認と純粋関数性の検証 (書き換えの規則を直接)
        var doubleKeigo = Keigo([new Clause.Japanese("ありがとう", ["ありがとう"]), new Clause.Japanese("ございます", ["ございます"])]);
        Assert.Equal("ありがとうございます", string.Concat(doubleKeigo.Select(c => c.First)), "二重敬語にしない");

        var pureInput = new List<Clause> { new Clause.Japanese("りょうかい", ["了解"]) };
        var pureOutput = Keigo(pureInput);
        Assert.Equal("了解", pureInput[0].First, "純粋関数として入力の Clause を書き換えない");
        Assert.Equal("承知いたしました", pureOutput[0].First, "戻り値の新しい Clause 列が敬語になる");

        var question = Keigo([new Clause.Japanese("みた？", ["見た？"])]);
        Assert.Equal("ご覧になりましたでしょうか？", question[0].First, "疑問文は相手への尊敬・丁寧形にする");

        var pastDa = Keigo([new Clause.Japanese("よんだ", ["読んだ"])]);
        Assert.Equal("拝読いたしました", pastDa[0].First, "動詞の過去形を「読んです」にしない");

        var nominalDa = Keigo([new Clause.Japanese("よていだ", ["予定だ"])]);
        Assert.Equal("予定です", nominalDa[0].First, "名詞+だ は です にする");

        var adj = Keigo([new Clause.Japanese("むずかしい", ["難しい"])]);
        Assert.Equal("難しいです", adj[0].First, "い形容詞の文末は です を付ける");

        var politeAlready = Keigo([new Clause.Japanese("かくにんいたします", ["確認いたします"])]);
        Assert.Equal("確認いたします", politeAlready[0].First, "すでに敬語の文末は変えない");

        var noFalseKyou = Keigo([new Clause.Japanese("いまにほん", ["今日本"])]);
        Assert.Equal("今日本", noFalseKyou[0].First, "「今日本」の途中を「本日」に誤置換しない");

        // 句読点・感嘆符・疑問符が別文節に分かれても元の文にリセットされない
        var splitPeriod = Keigo([new Clause.Japanese("きょうは", ["今日は"]), new Clause.Japanese("いく", ["行く"]), new Clause.Japanese("。", ["。"])]);
        Assert.Equal("本日は伺います。", string.Concat(splitPeriod.Select(c => c.First)), "別文節の句点でも敬語を保つ");

        var splitComma = Keigo([new Clause.Japanese("りょうかい", ["了解"]), new Clause.Japanese("、", ["、"])]);
        Assert.Equal("承知いたしました、", string.Concat(splitComma.Select(c => c.First)), "別文節の読点でも敬語を保つ");

        var splitExcl = Keigo([new Clause.Japanese("おしえて", ["教えて"]), new Clause.Japanese("！", ["！"])]);
        Assert.Equal("ご教示ください！", string.Concat(splitExcl.Select(c => c.First)), "別文節の感嘆符でも敬語を保つ");

        var splitQuest = Keigo([new Clause.Japanese("みた", ["見た"]), new Clause.Japanese("？", ["？"])]);
        Assert.Equal("ご覧になりましたでしょうか？", string.Concat(splitQuest.Select(c => c.First)), "別文節の疑問符でも尊敬・丁寧疑問形にする");

        // ですます調からの敬語変換
        var masu = Keigo([new Clause.Japanese("たべます", ["食べます"])]);
        Assert.Equal("いただきます", masu[0].First, "ですます調 (食べます) も敬語にする");

        var masuTeiru = Keigo([new Clause.Japanese("かくにんしています", ["確認しています"])]);
        Assert.Equal("確認しております", masuTeiru[0].First, "ですます調 (確認しています) も敬語にする");

        // 主語の手がかりによる尊敬語 / 謙譲語の自動判別
        var sonkeigo = Keigo([new Clause.Japanese("しゃちょうが", ["社長が"]), new Clause.Japanese("みます", ["見ます"])]);
        Assert.Equal("社長がご覧になります", string.Concat(sonkeigo.Select(c => c.First)), "目上が主語のときは尊敬語");

        var sonkeigoBefore = Keigo([new Clause.Japanese("きます", ["来ます"])], before: "お客様は");
        Assert.Equal("お越しになります", sonkeigoBefore[0].First, "直前の文脈に相手主語があるときも尊敬語");

        var kenjougo = Keigo([new Clause.Japanese("わたしが", ["私が"]), new Clause.Japanese("みます", ["見ます"])]);
        Assert.Equal("私が拝見いたします", string.Concat(kenjougo.Select(c => c.First)), "自分が主語のときは謙譲語");

        var afterSentenceBreak = Keigo([new Clause.Japanese("いきます", ["行きます"])], before: "お客様が来ました。");
        Assert.Equal("伺います", afterSentenceBreak[0].First, "句点で文が切れたら前の文の相手主語を引きずらない");

        var teHoshii = Keigo([new Clause.Japanese("みてほしい", ["見てほしい"])]);
        Assert.Equal("ご覧いただけますでしょうか", teHoshii[0].First, "てほしい系も正しく敬語になる");

        // 途中の読点 (、) で文末敬語に化けないこと
        var midComma = Keigo([new Clause.Japanese("みて、", ["見て、"]), new Clause.Japanese("れんらくする", ["連絡する"])]);
        Assert.Equal("見て、ご連絡いたします", string.Concat(midComma.Select(c => c.First)), "途中の読点を文末の『ご覧ください、』にしない");

        // 五段サ行動詞 (押した・思い出した) を『押いたしました』にせず『押しました』にし、サ変動詞 (完了した) は『完了いたしました』にする
        var godanSa = Keigo([new Clause.Japanese("おした", ["押した"])]);
        Assert.Equal("押しました", godanSa[0].First, "五段サ行は『押いたしました』にせず『押しました』");

        var suruNoun = Keigo([new Clause.Japanese("かんりょうした", ["完了した"])]);
        Assert.Equal("完了いたしました", suruNoun[0].First, "サ変動詞は『完了いたしました』");

        // 疑問文の誤変換防止 (食べました？・危ない？・可愛い？)
        var politeQuest = Keigo([new Clause.Japanese("たべました？", ["食べました？"])]);
        Assert.Equal("食べましたでしょうか？", politeQuest[0].First, "『食べまされましたでしょうか？』にしない");

        var adjQuest = Keigo([new Clause.Japanese("あぶない？", ["危ない？"])]);
        Assert.Equal("危ないでしょうか？", adjQuest[0].First, "『危ございませんでしょうか？』にしない");

        // 会社・ビジネス実戦 (複文接続・二重敬語回避・メール定型)
        var compound = Keigo([new Clause.Japanese("しゅうせいしたから、", ["修正したから、"]), new Clause.Japanese("みてほしい", ["見てほしい"])]);
        Assert.Equal("修正いたしましたので、ご覧いただけますでしょうか", string.Concat(compound.Select(c => c.First)), "複文の『〜したから』もビジネス敬語にする");

        var compoundKedo = Keigo([new Clause.Japanese("よていだけど、", ["予定だけど、"]), new Clause.Japanese("れんらくする", ["連絡する"])]);
        Assert.Equal("予定ですが、ご連絡いたします", string.Concat(compoundKedo.Select(c => c.First)), "名詞+だけど → ですが");

        var bizQuest = Keigo([new Clause.Japanese("かくにんした？", ["確認した？"])]);
        Assert.Equal("ご確認いただけましたでしょうか？", bizQuest[0].First, "二重敬語『ご確認されましたでしょうか』を避ける");

        var doneQuest = Keigo([new Clause.Japanese("おわった？", ["終わった？"])]);
        Assert.Equal("お済みでしょうか？", doneQuest[0].First, "ビジネスで自然な完了確認");

        var bizIdiom = Keigo([new Clause.Japanese("おせわになります", ["お世話になります"])]);
        Assert.Equal("お世話になっております", bizIdiom[0].First, "メール書き出し定型");

        // 複数文節に分かれた定型句マージ・ごご重複防止・否定形・相手主語の確認系
        var splitCompanyOriginal = new List<Clause> { new Clause.Japanese("うちの", ["うちの"]), new Clause.Japanese("かいしゃ", ["会社"]), new Clause.Japanese("から", ["から"]) };
        var splitCompany = Keigo(splitCompanyOriginal);
        Assert.Equal(3, splitCompanyOriginal.Count, "定型句マージ時も入力リストは変更しない");
        Assert.Equal("弊社から", string.Concat(splitCompany.Select(c => c.First)), "文中の複数文節定型句もマージして敬語化");

        var noDupGo = Keigo([new Clause.Japanese("ごれんらくする", ["ご連絡する"])]);
        Assert.Equal("ご連絡いたします", noDupGo[0].First, "『ごご連絡いたします』にならない");

        var negTeiru = Keigo([new Clause.Japanese("かくにんしてない", ["確認してない"])]);
        Assert.Equal("確認しておりません", negTeiru[0].First, "『〜てない』を『〜ておりません』にする");

        var bossCheck = Keigo([new Clause.Japanese("ぶちょうが", ["部長が"]), new Clause.Japanese("かくにんする", ["確認する"])]);
        Assert.Equal("部長がご確認になります", string.Concat(bossCheck.Select(c => c.First)), "目上主語の確認する → ご確認になります");

        var askNegative = Keigo([new Clause.Japanese("おしえてくれない？", ["教えてくれない？"])]);
        Assert.Equal("ご教示いただけませんでしょうか？", askNegative[0].First, "〜てくれない？ → いただけませんでしょうか？");

        // 読点直後の即時複文変換・過去否定・勧誘形・割合記号+だ
        var commaImmediate = Keigo([new Clause.Japanese("しゅうせいしたから、", ["修正したから、"])]);
        Assert.Equal("修正いたしましたので、", commaImmediate[0].First, "読点直後でまだ続きを打っていなくても複文接続を即時変換");

        var pastNeg = Keigo([new Clause.Japanese("おわってなかった", ["終わってなかった"])]);
        Assert.Equal("終わっておりませんでした", pastNeg[0].First, "〜てなかった → 〜ておりませんでした");

        var volitional = Keigo([new Clause.Japanese("そうだんしよう", ["相談しよう"])]);
        Assert.Equal("ご相談いたしましょう", volitional[0].First, "〜しよう → 〜いたしましょう");

        var percentDa = Keigo([new Clause.Japanese("100%だ", ["100%だ"])]);
        Assert.Equal("100%です", percentDa[0].First, "記号+だ → です");

        var iterationDa = Keigo([new Clause.Japanese("いろいろだ", ["色々だ"])]);
        Assert.Equal("色々です", iterationDa[0].First, "々+だ → です");

        // 尊敬語と謙譲語のさらなる判別 (進行形・自分主語の疑問文・〜てくれた)
        var bossProgressive = Keigo([new Clause.Japanese("ぶちょうが", ["部長が"]), new Clause.Japanese("みている", ["見ている"])]);
        Assert.Equal("部長がご覧になっています", string.Concat(bossProgressive.Select(c => c.First)), "目上主語の進行形 → ご覧になっています");

        var selfQuestion = Keigo([new Clause.Japanese("わたしが", ["私が"]), new Clause.Japanese("おくった？", ["送った？"])]);
        Assert.Equal("私がお送りいたしましたでしょうか？", string.Concat(selfQuestion.Select(c => c.First)), "自分主語の疑問文は謙譲語");

        var clientGave = Keigo([new Clause.Japanese("おきゃくさまが", ["お客様が"]), new Clause.Japanese("おくってくれた", ["送ってくれた"])]);
        Assert.Equal("お客様がお送りくださいました", string.Concat(clientGave.Select(c => c.First)), "〜てくれた → お送りくださいました");

        // 口語 → ビジネス書き言葉の言い換え (後で → 後ほど 等)
        var atode = Keigo([new Clause.Japanese("あとで", ["後で"]), new Clause.Japanese("おくる", ["送る"])]);
        Assert.Equal("後ほどお送りいたします", string.Concat(atode.Select(c => c.First)), "後で → 後ほど");

        var konaida = Keigo([new Clause.Japanese("こないだの", ["こないだの"]), new Clause.Japanese("けん", ["件"])]);
        Assert.Equal("先日の件", string.Concat(konaida.Select(c => c.First)), "こないだの → 先日の");

        var ikaga = Keigo([new Clause.Japanese("どうだった？", ["どうだった？"])]);
        Assert.Equal("いかがでしたでしょうか？", ikaga[0].First, "どうだった？ → いかがでしたでしょうか？");

        // 誤爆防止 (午後で・早急に・ものすごく) とビジネス感謝・謝罪表現
        var gogo = Keigo([new Clause.Japanese("ごごで", ["午後で"]), new Clause.Japanese("おねがい", ["お願い"])]);
        Assert.Equal("午後でお願いいたします", string.Concat(gogo.Select(c => c.First)), "「午後で」を「午後ほど」に誤爆しない");

        var soukyuu = Keigo([new Clause.Japanese("そうきゅうに", ["早急に"]), new Clause.Japanese("たいおうする", ["対応する"])]);
        Assert.Equal("早急に対応いたします", string.Concat(soukyuu.Select(c => c.First)), "「早急に」を「早急遽」に誤爆しない");

        var thanksBiz = Keigo([new Clause.Japanese("かくにんしてくれてありがとう", ["確認してくれてありがとう"])]);
        Assert.Equal("ご確認いただきありがとうございます", thanksBiz[0].First, "〜してくれてありがとう → ご〜いただきありがとうございます");

        // 客 → お客様、客室誤爆防止、来るのでの自他判別 (読点が別文節・確定済み文脈のときも主語を引きずらない)
        var kyakuKuru = Keigo([new Clause.Japanese("きゃくが", ["客が"]), new Clause.Japanese("くるので、", ["来るので、"]), new Clause.Japanese("じゅんびする", ["準備する"])]);
        Assert.Equal("お客様がお越しになりますので、準備いたします", string.Concat(kyakuKuru.Select(c => c.First)), "客→お客様 & 相手主語の来るので→お越しになりますので");

        var kyakuKuruSplitComma = Keigo([new Clause.Japanese("きゃくが", ["客が"]), new Clause.Japanese("くるので", ["来るので"]), new Clause.Japanese("、", ["、"]), new Clause.Japanese("じゅんびする", ["準備する"])]);
        Assert.Equal("お客様がお越しになりますので、準備いたします", string.Concat(kyakuKuruSplitComma.Select(c => c.First)), "読点が別文節でも『準備なさいます』にしない");

        var kyakuKuruAfterBefore = Keigo([new Clause.Japanese("じゅんびする", ["準備する"])], before: "お客様がお越しになりますので、");
        Assert.Equal("準備いたします", kyakuKuruAfterBefore[0].First, "読点まで確定済みでも前の節の主語を引きずらない");

        var subjectWithComma = Keigo([new Clause.Japanese("おきゃくさまは", ["お客様は"]), new Clause.Japanese("、", ["、"]), new Clause.Japanese("みます", ["見ます"])]);
        Assert.Equal("お客様は、ご覧になります", string.Concat(subjectWithComma.Select(c => c.First)), "主語直後の読点では尊敬語を維持する");

        var selfKuru = Keigo([new Clause.Japanese("くるので、", ["来るので、"]), new Clause.Japanese("まって", ["待って"])]);
        Assert.Equal("参りますので、少々お待ちください", string.Concat(selfKuru.Select(c => c.First)), "自分主語の来るので→参りますので");

        var kyakushitsu = Keigo([new Clause.Japanese("きゃくしつを", ["客室を"]), new Clause.Japanese("かくにんする", ["確認する"])]);
        Assert.Equal("客室を確認いたします", string.Concat(kyakushitsu.Select(c => c.First)), "「客室」を「お客様室」に誤爆しない");

        // 〜てくれて の文脈振り分け (感謝が続く → いただき / 相手主語の経過 → くださり)
        var tekureteThanks = Keigo([new Clause.Japanese("おしえてくれて", ["教えてくれて"]), new Clause.Japanese("たすかった", ["助かった"])]);
        Assert.Equal("ご教示いただき大変助かりました", string.Concat(tekureteThanks.Select(c => c.First)), "感謝・恩恵が続くときは『〜いただき』");

        var tekureteBoss = Keigo([new Clause.Japanese("ぶちょうが", ["部長が"]), new Clause.Japanese("おくってくれて、", ["送ってくれて、"]), new Clause.Japanese("たすかった", ["助かった"])]);
        Assert.Equal("部長がお送りいただき大変助かりました", string.Concat(tekureteBoss.Select(c => c.First)).Replace("いただき、", "いただき"), "助かった直前は『〜いただき』");

        var tekureteAction = Keigo([new Clause.Japanese("ぶちょうが", ["部長が"]), new Clause.Japanese("おくってくれて、", ["送ってくれて、"]), new Clause.Japanese("かくにんした", ["確認した"])]);
        Assert.Equal("部長がお送りくださり、確認いたしました", string.Concat(tekureteAction.Select(c => c.First)), "相手主語＋一般動作が続くときは『〜くださり』");

        // 拡充した語彙・ビジネス表現・依頼・疑問・尊敬語
        var hisashiburi = Keigo([new Clause.Japanese("ひさしぶり", ["ひさしぶり"])]);
        Assert.Equal("ご無沙汰しております", hisashiburi[0].First, "ひさしぶり → ご無沙汰しております");

        var tsuideni = Keigo([new Clause.Japanese("ついでに", ["ついでに"]), new Clause.Japanese("せつめいする", ["説明する"])]);
        Assert.Equal("併せてご説明いたします", string.Concat(tsuideni.Select(c => c.First)), "ついでに → 併せて / 説明する → ご説明いたします");

        var received = Keigo([new Clause.Japanese("うけとった", ["受け取った"])]);
        Assert.Equal("拝受いたしました", received[0].First, "受け取った → 拝受いたしました");

        var bossApproved = Keigo([new Clause.Japanese("ぶちょうが", ["部長が"]), new Clause.Japanese("しょうにんした", ["承認した"])]);
        Assert.Equal("部長がご承認なさいました", string.Concat(bossApproved.Select(c => c.First)), "目上主語の承認した → ご承認なさいました");

        var fixRequest = Keigo([new Clause.Japanese("しゅうせいしてほしい？", ["修正してほしい？"])]);
        Assert.Equal("ご修正いただけますでしょうか？", fixRequest[0].First, "修正してほしい？ → ご修正いただけますでしょうか？");

        var reachableQuest = Keigo([new Clause.Japanese("とどいた？", ["届いた？"])]);
        Assert.Equal("届きましたでしょうか？", reachableQuest[0].First, "届いた？ → 届きましたでしょうか？");

        var tekureteExplain = Keigo([new Clause.Japanese("せつめいしてくれて", ["説明してくれて"]), new Clause.Japanese("ありがとう", ["ありがとう"])]);
        Assert.Equal("ご説明いただきありがとうございます", string.Concat(tekureteExplain.Select(c => c.First)), "説明してくれて＋ありがとう → ご説明いただきありがとうございます");

        // 基本動詞の敬語表現 (着る/寝る/座る/尋ねる/待つ)
        var bossWear = Keigo([new Clause.Japanese("しゃちょうが", ["社長が"]), new Clause.Japanese("きた", ["着た"])]);
        Assert.Equal("社長がお召しになりました", string.Concat(bossWear.Select(c => c.First)), "社長が着た → お召しになりました");

        var selfWait = Keigo([new Clause.Japanese("まっている", ["待っている"])]);
        Assert.Equal("お待ちしております", selfWait[0].First, "待っている → お待ちしております");

        var selfAsk = Keigo([new Clause.Japanese("たずねた", ["尋ねた"])]);
        Assert.Equal("伺いました", selfAsk[0].First, "尋ねた → 伺いました");

        var sitDown = Keigo([new Clause.Japanese("すわって", ["座って"])]);
        Assert.Equal("お掛けください", sitDown[0].First, "座って → お掛けください");

        // どこに行くの / どこに行くの？ (どこ→どちら & 〜の疑問・確認)
        var dokoNiIkuno = Keigo([new Clause.Japanese("どこに", ["どこに"]), new Clause.Japanese("いくの", ["行くの"])]);
        Assert.Equal("どちらに行かれますか", string.Concat(dokoNiIkuno.Select(c => c.First)), "どこに行くの → どちらに行かれますか");

        var dokoNiIkunoQuest = Keigo([new Clause.Japanese("どこに", ["どこに"]), new Clause.Japanese("いくの？", ["行くの？"])]);
        Assert.Equal("どちらに行かれますでしょうか？", string.Concat(dokoNiIkunoQuest.Select(c => c.First)), "どこに行くの？ → どちらに行かれますでしょうか？");

        // あったら・あれば ＝ ございましたら (1文節/2文節 & 誤爆防止)
        var mondaiAreba = Keigo([new Clause.Japanese("もんだいがあれば、", ["問題があれば、"]), new Clause.Japanese("れんらくして", ["連絡して"])]);
        Assert.Equal("問題がございましたら、ご連絡ください", string.Concat(mondaiAreba.Select(c => c.First)), "問題があれば → 問題がございましたら");

        var splitAttara = Keigo([new Clause.Japanese("しつもんが", ["質問が"]), new Clause.Japanese("あったら、", ["あったら、"]), new Clause.Japanese("おしえて", ["教えて"])]);
        Assert.Equal("質問がございましたら、ご教示ください", string.Concat(splitAttara.Select(c => c.First)), "2文節に分かれた『あったら、』→ ございましたら、");

        var kaiteAttara = Keigo([new Clause.Japanese("かいて", ["書いて"]), new Clause.Japanese("あったら", ["あったら"])]);
        Assert.Equal("書いてあったら", string.Concat(kaiteAttara.Select(c => c.First)), "補助動詞の『書いてあったら』は『書いてございましたら』に誤爆しない");

        // 推量表現 (はずだ/みたいだ/らしい/そうだ/に違いない/じゃないか/大丈夫+推量)
        var hazuda = Keigo([new Clause.Japanese("とどくはずだ", ["届くはずだ"])]);
        Assert.Equal("届くはずです", hazuda[0].First, "届くはずだ → 届くはずです");

        var mitaida = Keigo([new Clause.Japanese("おわるみたいだ", ["終わるみたいだ"])]);
        Assert.Equal("終わるみたいです", mitaida[0].First, "終わるみたいだ → 終わるみたいです");

        var daijoubuKamo = Keigo([new Clause.Japanese("だいじょうぶかも", ["大丈夫かも"])]);
        Assert.Equal("問題ないかもしれません", daijoubuKamo[0].First, "大丈夫かも → 問題ないかもしれません (問題ございませんかもしれませんにしない)");

        var daijoubuToOmou = Keigo([new Clause.Japanese("だいじょうぶだとおもう", ["大丈夫だと思う"])]);
        Assert.Equal("問題ないかと存じます", daijoubuToOmou[0].First, "大丈夫だと思う → 問題ないかと存じます");

        var chigainai = Keigo([new Clause.Japanese("まちがいに", ["間違いに"]), new Clause.Japanese("ちがいない", ["違いない"])]);
        Assert.Equal("間違いに違いありません", string.Concat(chigainai.Select(c => c.First)), "〜に違いない → 〜に違いありません");

        var janaika = Keigo([new Clause.Japanese("まにあうんじゃないか", ["間に合うんじゃないか"])]);
        Assert.Equal("間に合うのではないでしょうか", janaika[0].First, "〜んじゃないか → 〜のではないでしょうか");

        var kamoMid = Keigo([new Clause.Japanese("おくれるかもだけど、", ["遅れるかもだけど、"]), new Clause.Japanese("いく", ["行く"])]);
        Assert.Equal("遅れるかもしれませんが、伺います", string.Concat(kamoMid.Select(c => c.First)), "〜かもだけど、 → 〜かもしれませんが、");

        var kamoQuest = Keigo([new Clause.Japanese("とどくかも？", ["届くかも？"])]);
        Assert.Equal("届くでしょうか？", kamoQuest[0].First, "届くかも？ → 届くでしょうか？");

        // OFF (既定) なら通常のまま
        var off = new Keyboard(live: true);
        off.Type("ryoukai");
        Assert.True(off.Showing != "承知いたしました", "OFF は通常のまま: " + off.Showing);

        // LateResults = true (実アプリ相当) のライブ変換→確定 (CommittedDisplay) でも敬語が適用されること
        var lateSettings = new Settings { LiveConversion = true, KeigoMode = true };
        var lateSession = new TestSession(() => lateSettings, lateResults: true);
        foreach (var ch in "ryoukai") lateSession.HandleKey(0, ch, false, false, false, false);
        var lateCommit = lateSession.HandleKey(VirtualKeys.Return, null, false, false, false, false);
        Assert.Equal("承知いたしました", lateCommit.Commits.Single().Text, "LateResults=true の確定でも敬語が消えない");

        // 名詞+助詞「で」や副詞・接続の「〜て」に「ください」を誤爆しないこと
        foreach (var (reading, text) in new[]
        {
            ("かいぎで", "会議で"),
            ("めーるで", "メールで"),
            ("すべて", "全て"),
            ("はじめて", "初めて"),
            ("あらためて", "改めて"),
            ("にかんして", "に関して"),
            ("として", "として"),
            ("たんとうしゃあて", "担当者宛て"),
            ("わりあて", "割り当て"),
            ("くみたて", "組み立て"),
            ("にかいだて", "二階建て"),
            ("おもいで", "思い出"),
            ("でんしゃおくれて", "電車遅れて"),
        })
        {
            var kept = Keigo([new Clause.Japanese(reading, [text])]);
            Assert.Equal(text, kept[0].First, $"非依頼の『{text}』に『ください』を誤爆しない");
        }
        Assert.Equal("結んでください", Keigo([new Clause.Japanese("むすんで", ["結んで"])])[0].First, "動詞の『結んで』には『ください』が付く");
        Assert.Equal("繋いでください", Keigo([new Clause.Japanese("つないで", ["繋いで"])])[0].First, "動詞の『繋いで』には『ください』が付く");
        Assert.Equal("捨ててください", Keigo([new Clause.Japanese("すてて", ["捨てて"])])[0].First, "名詞の『〜捨て』と違い、動詞の『捨てて』には『ください』が付く");

        // 追加語彙の確認 (〜しとく / 〜してみる / 対応できない / 〜してもらえる？)
        Assert.Equal("確認しておきます", Keigo([new Clause.Japanese("かくにんしとく", ["確認しとく"])])[0].First);
        Assert.Equal("調べてみます", Keigo([new Clause.Japanese("しらべてみる", ["調べてみる"])])[0].First);
        Assert.Equal("対応いたしかねます", Keigo([new Clause.Japanese("たいおうできない", ["対応できない"])])[0].First);
        Assert.Equal("ご確認いただけますでしょうか？", Keigo([new Clause.Japanese("かくにんしてもらえる？", ["確認してもらえる？"])])[0].First);

        // 動詞の尊敬語・謙譲語の言い換え網羅確認
        Assert.Equal("召し上がります", Keigo([new Clause.Japanese("しゃちょうが", ["社長が"]), new Clause.Japanese("たべる", ["食べる"])])[1].First);
        Assert.Equal("お亡くなりになりました", Keigo([new Clause.Japanese("せんせいが", ["先生が"]), new Clause.Japanese("しんだ", ["死んだ"])])[1].First);
        Assert.Equal("お話しになります", Keigo([new Clause.Japanese("ぶちょうが", ["部長が"]), new Clause.Japanese("はなす", ["話す"])])[1].First);
        Assert.Equal("お預かりになります", Keigo([new Clause.Japanese("おきゃくさまが", ["お客様が"]), new Clause.Japanese("あずかる", ["預かる"])])[1].First);
        Assert.Equal("差し上げます", Keigo([new Clause.Japanese("あげる", ["あげる"])])[0].First);
        Assert.Equal("おります", Keigo([new Clause.Japanese("いる", ["いる"])])[0].First);
        Assert.Equal("拝見しております", Keigo([new Clause.Japanese("みている", ["見ている"])])[0].First);
        Assert.Equal("拝読いたしました", Keigo([new Clause.Japanese("よみました", ["読みました"])])[0].First);
        Assert.Equal("申し上げております", Keigo([new Clause.Japanese("いっている", ["言っている"])])[0].First);
        Assert.Equal("お預かりいたします", Keigo([new Clause.Japanese("あずかる", ["預かる"])])[0].First);
        Assert.Equal("お届けいたしました", Keigo([new Clause.Japanese("とどけた", ["届けた"])])[0].First);

        // 複合五段サ行動詞を「〜いたしました」と誤爆しないこと + ビジネスクッション言葉
        Assert.Equal("取り消しました", Keigo([new Clause.Japanese("とりけした", ["取り消した"])])[0].First);
        Assert.Equal("見直しました", Keigo([new Clause.Japanese("みなおした", ["見直した"])])[0].First);
        Assert.Equal("折り返します", Keigo([new Clause.Japanese("おりかえす", ["折り返す"])])[0].First);
        Assert.Equal("思い出しました", Keigo([new Clause.Japanese("おもいだした", ["思い出した"])])[0].First);
        Assert.Equal("恐れ入りますが", Keigo([new Clause.Japanese("おそれいりますが", ["恐れ入りますが"])])[0].First);
        Assert.Equal("差し支えなければ", Keigo([new Clause.Japanese("さしつかえなければ", ["差し支えなければ"])])[0].First);

        // 2 文節に分かれた既敬語の重複防止 (お世話+になっております / 失礼+いたします / お待たせ+いたしました / お先に+失礼します)
        Assert.Equal("お世話になっております", string.Concat(Keigo([new Clause.Japanese("おせわ", ["お世話"]), new Clause.Japanese("になっております", ["になっております"])]).Select(c => c.First)));
        Assert.Equal("失礼いたします", string.Concat(Keigo([new Clause.Japanese("しつれい", ["失礼"]), new Clause.Japanese("いたします", ["いたします"])]).Select(c => c.First)));
        Assert.Equal("お待たせいたしました", string.Concat(Keigo([new Clause.Japanese("おまたせ", ["お待たせ"]), new Clause.Japanese("いたしました", ["いたしました"])]).Select(c => c.First)));
        Assert.Equal("お先に失礼いたします", string.Concat(Keigo([new Clause.Japanese("おさきに", ["お先に"]), new Clause.Japanese("しつれいします", ["失礼します"])]).Select(c => c.First)));

        // 2 文節に分かれた「〜て / 〜で + 補助動詞」の精度確認 (みる/ない/ある/おく/いく/いい？)
        Assert.Equal("調べてみます", string.Concat(Keigo([new Clause.Japanese("しらべて", ["調べて"]), new Clause.Japanese("みる", ["見る"])]).Select(c => c.First)));
        Assert.Equal("書いてみましたでしょうか？", string.Concat(Keigo([new Clause.Japanese("かいて", ["書いて"]), new Clause.Japanese("みた？", ["見た？"])]).Select(c => c.First)));
        Assert.Equal("確認しておりません", string.Concat(Keigo([new Clause.Japanese("かくにんして", ["確認して"]), new Clause.Japanese("ない", ["ない"])]).Select(c => c.First)));
        Assert.Equal("届いておりませんでした", string.Concat(Keigo([new Clause.Japanese("とどいて", ["届いて"]), new Clause.Japanese("いなかった", ["いなかった"])]).Select(c => c.First)));
        Assert.Equal("書いてあります", string.Concat(Keigo([new Clause.Japanese("かいて", ["書いて"]), new Clause.Japanese("ある", ["ある"])]).Select(c => c.First)));
        Assert.Equal("確認しておきます", string.Concat(Keigo([new Clause.Japanese("かくにんして", ["確認して"]), new Clause.Japanese("おく", ["おく"])]).Select(c => c.First)));
        Assert.Equal("進めてまいります", string.Concat(Keigo([new Clause.Japanese("すすめて", ["進めて"]), new Clause.Japanese("いく", ["いく"])]).Select(c => c.First)));
        Assert.Equal("確認してよろしいでしょうか？", string.Concat(Keigo([new Clause.Japanese("かくにんして", ["確認して"]), new Clause.Japanese("いい？", ["いい？"])]).Select(c => c.First)));
        Assert.Equal("確認していただけますでしょうか？", string.Concat(Keigo([new Clause.Japanese("かくにんして", ["確認して"]), new Clause.Japanese("もらえますか？", ["もらえますか？"])]).Select(c => c.First)));

        // 常体敬語動詞の丁寧化・二重敬語防止・業務定番表現
        Assert.Equal("おっしゃいました", Keigo([new Clause.Japanese("おっしゃった", ["おっしゃった"])])[0].First);
        Assert.Equal("くださいました", Keigo([new Clause.Japanese("くださった", ["くださった"])])[0].First);
        Assert.Equal("いただきました", Keigo([new Clause.Japanese("いただいた", ["いただいた"])])[0].First);
        Assert.Equal("ご提出ください", Keigo([new Clause.Japanese("ていしゅつして", ["提出して"])])[0].First);
        Assert.Equal("ご利用ください", Keigo([new Clause.Japanese("りようして", ["利用して"])])[0].First);
        Assert.Equal("拝見できかねます", Keigo([new Clause.Japanese("みられない", ["見られない"])])[0].First);
        Assert.Equal("チームがご覧になります", string.Concat(Keigo([new Clause.Japanese("ちーむが", ["チームが"]), new Clause.Japanese("みます", ["見ます"])]).Select(c => c.First)));
        Assert.Equal("当方が拝見いたします", string.Concat(Keigo([new Clause.Japanese("とうほうが", ["当方が"]), new Clause.Japanese("みます", ["見ます"])]).Select(c => c.First)));

        // 「いいですか？ / 良いですか？ / 〜ていいですか？」→「よろしいでしょうか？」
        Assert.Equal("よろしいでしょうか？", Keigo([new Clause.Japanese("いいですか？", ["いいですか？"])])[0].First);
        Assert.Equal("よろしいでしょうか？", Keigo([new Clause.Japanese("よいですか？", ["良いですか？"])])[0].First);
        Assert.Equal("確認してもよろしいでしょうか？", Keigo([new Clause.Japanese("かくにんしていいですか？", ["確認していいですか？"])])[0].First);
        Assert.Equal("確認してよろしいでしょうか？", string.Concat(Keigo([new Clause.Japanese("かくにんして", ["確認して"]), new Clause.Japanese("いいですか？", ["いいですか？"])]).Select(c => c.First)));
        Assert.Equal("これでよろしいでしょうか？", Keigo([new Clause.Japanese("これでいいですか？", ["これでいいですか？"])])[0].First);
        Assert.Equal("明日がよろしいでしょうか？", Keigo([new Clause.Japanese("あしたがいいですか？", ["明日がいいですか？"])])[0].First);

        // 変換後に Space を押すと、書き換えた形と元の文字 (書き換える前に変換エンジンが返した文字) だけが候補に出て戻せること
        var revertLive = new Keyboard(live: true, converter: Ryoukai()) { KeigoMode = true };
        revertLive.Type("ryoukai");
        Assert.Equal("承知いたしました", revertLive.Showing);
        revertLive.Press(VirtualKeys.Space);
        Assert.Equal("承知いたしました,了解", string.Join(",", revertLive.Host.View!.Candidates), "Space で書き換えた形と元の表現だけが候補に出る");
        revertLive.SelectCandidate(1);
        revertLive.Press(VirtualKeys.Return);
        Assert.Equal("了解", revertLive.Host.Document, "Space から元の表現を選んで確定できる");

        var revertManual = new Keyboard(live: false, converter: Ryoukai()) { KeigoMode = true };
        revertManual.Type("ryoukai ");
        Assert.Equal("承知いたしました", revertManual.Showing);
        Assert.True(revertManual.Host.View!.Candidates.Contains("了解"), "変換候補に元の表現 (了解) が含まれる: " + string.Join(",", revertManual.Host.View.Candidates));
        while (revertManual.Showing != "了解")
            revertManual.Press(VirtualKeys.Space);
        revertManual.Press(VirtualKeys.Return);
        Assert.Equal("了解", revertManual.Host.Document, "Space で候補を送って元の常体 (了解) に戻せる");

        // 逆向きの例: ON でも変えてはいけない入力 (引用・固有名詞・客観・後でを含む熟語・英字混在)
        Assert.Equal("「了解」", string.Concat(Keigo([new Clause.Japanese("「", ["「"]), new Clause.Japanese("りょうかい", ["了解"]), new Clause.Japanese("」", ["」"])]).Select(c => c.First)), "カギ括弧で囲まれた引用は変えない");
        Assert.Equal("「了解」", Keigo([new Clause.Japanese("「りょうかい」", ["「了解」"])])[0].First, "単一文節の引用は変えない");
        Assert.Equal("「後で」と申し上げました", string.Concat(Keigo([new Clause.Japanese("「あとで」と", ["「後で」と"]), new Clause.Japanese("いった", ["言った"])]).Select(c => c.First)), "引用内の語は変えず、外の地の文だけ敬語にする");
        Assert.Equal("株式会社山田", Keigo([new Clause.Japanese("かぶしきがいしゃやまだ", ["株式会社山田"])])[0].First, "固有名詞は変えない");
        Assert.Equal("東日本", Keigo([new Clause.Japanese("ひがしにほん", ["東日本"])])[0].First, "固有名詞の途中を変えない");
        Assert.Equal("客観", Keigo([new Clause.Japanese("きゃっかん", ["客観"])])[0].First, "客観の「客」をお客様にしない");
        Assert.Equal("客室", Keigo([new Clause.Japanese("きゃくしつ", ["客室"])])[0].First, "客室の「客」をお客様にしない");
        Assert.Equal("観客", Keigo([new Clause.Japanese("かんきゃく", ["観客"])])[0].First, "観客の「客」をお客様にしない");
        Assert.Equal("客観的に拝見いたします", string.Concat(Keigo([new Clause.Japanese("きゃっかんてきに", ["客観的に"]), new Clause.Japanese("みる", ["見る"])]).Select(c => c.First)), "客観の「客」で尊敬語 (ご覧になります) に誤爆しない");
        Assert.Equal("前後で確認", Keigo([new Clause.Japanese("ぜんごでかくにん", ["前後で確認"])])[0].First, "「前後で」の途中を後ほどにしない");
        Assert.Equal("午後で調整", Keigo([new Clause.Japanese("ごごでちょうせい", ["午後で調整"])])[0].First, "「午後で」の途中を後ほどにしない");
        Assert.Equal("食後で構いません", Keigo([new Clause.Japanese("しょくごでかまいません", ["食後で構いません"])])[0].First, "「食後で」の途中を後ほどにしない");
        Assert.Equal("githubに上げた", string.Concat(Keigo([new Clause.English("github", ["github"]), new Clause.Japanese("に", ["に"]), new Clause.Japanese("あげた", ["上げた"])]).Select(c => c.First)), "英字混在の「上げた」を「差し上げました」に誤爆しない");

        var mixedEnglish = new Keyboard(live: true) { KeigoMode = true };
        mixedEnglish.Type("githubniageta");
        var mixedShowing = mixedEnglish.Showing ?? "";
        Assert.True(mixedShowing.StartsWith("github", StringComparison.OrdinalIgnoreCase), "英字混在入力の英字部分を壊さない: " + mixedShowing);
        Assert.True(!mixedShowing.Contains("差し上げ", StringComparison.Ordinal), "githubniageta を差し上げに誤爆しない: " + mixedShowing);

        // ライブ変換・Space 変換・確定 (LateResults 含む) の 3 つが同じ敬語結果になること
        var liveKb = new Keyboard(live: true) { KeigoMode = true };
        liveKb.Type("kakuninshita");
        Assert.Equal("確認いたしました", liveKb.Showing, "ライブ変換の敬語結果");
        liveKb.Press(VirtualKeys.Space);
        Assert.Equal("確認いたしました", liveKb.Showing, "Space 変換の敬語結果");
        liveKb.Press(VirtualKeys.Return);
        Assert.Equal("確認いたしました", liveKb.Host.Document, "確定の敬語結果");

        // 常体候補を選んで確定したあと、敬語は誤学習されず常体が学習されること (OFF 時の次変換で確認)
        var learnKb = new Keyboard(live: true, converter: Ryoukai()) { KeigoMode = true };
        learnKb.Type("ryoukai");
        learnKb.Press(VirtualKeys.Space);
        var plainIndex = learnKb.Host.View!.Candidates.ToList().IndexOf("了解");
        Assert.True(plainIndex >= 0, "常体候補が含まれる");
        learnKb.SelectCandidate(plainIndex);
        learnKb.Press(VirtualKeys.Return);
        Assert.Equal("了解", learnKb.Host.Document);

        learnKb.KeigoMode = false;
        learnKb.Type("ryoukai ");
        Assert.Equal("了解", learnKb.Showing, "敬語モード ON で常体を選んで確定したあと、OFF に戻した次の変換でも敬語が誤学習されない");
        learnKb.Press(VirtualKeys.Return);

        learnKb.KeigoMode = true;
        learnKb.Type("ryoukai");
        Assert.Equal("承知いたしました", learnKb.Showing, "再び ON にすると敬語になる");
    }
    [Fact]
    public static void KeigoMode_ContinueAfterConversionRestoresOriginalWithoutReorderingOrLearning()
    {
        // ContinueAfterConversion で書き換えた文節の元の文字を選んだあとに続けて打って再変換しても、
        // 候補の順 (書き換えた形 → 元の文字) を崩さず、選び直して確定しても元の文字を変換履歴に覚えない
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history, converter: Ryoukai()) { KeigoMode = true, ContinueAfterConversion = true };
        k.Type("ryoukai ");
        Assert.Equal("承知いたしました,了解", string.Join(",", k.Host.View!.Candidates));
        k.Press(VirtualKeys.Space);
        Assert.Equal("了解", k.Showing);

        k.Type("a\b ");
        Assert.Equal("了解", k.Showing, "前に選んでいた元の文字を復元する");
        Assert.Equal("承知いたしました,了解", string.Join(",", k.Host.View!.Candidates), "候補の順を変えない");
        Assert.Equal(1, k.Host.View.SelectedIndex);

        // 候補を 1 周させて元の文字を選び直して確定しても、書き換える前の元の文字は学習しない
        k.Press(VirtualKeys.Space);
        k.Press(VirtualKeys.Space);
        Assert.Equal("了解", k.Showing);
        k.Press(VirtualKeys.Return);
        Assert.Equal("了解", k.Host.Document);
        Assert.Null(history.Get("りょうかい"));
    }
}
