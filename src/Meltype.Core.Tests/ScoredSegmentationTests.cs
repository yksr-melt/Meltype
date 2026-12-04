// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Detection;
using Meltype.Input;

namespace Meltype.Tests;

/// <summary>区切りを重みで選ぶ (ReadingLattice.cs) のテスト。α版「区切りを点数で選ぶ」(#235) のときに足した例。</summary>
internal static class ScoredSegmentationTests
{
    private static readonly CompositionDetector Detector = CreateDetector();

    private static CompositionDetector CreateDetector()
    {
        var detector = CompositionDetector.CreateDefault();
        return detector;
    }

    /// <summary>打って Enter で確定した文字列 (変換エンジンは使わないので、日本語はかなのまま)。</summary>
    private static string Type(string typed)
    {
        var session = new TestSession(() => new Settings { LiveConversion = false }, detector: Detector);
        var output = "";
        foreach (var character in typed + "\n")
        {
            var vk = character == '\n' ? VirtualKeys.Return : char.ToUpperInvariant(character);
            var result = session.HandleKey(vk, character == '\n' ? null : character, char.IsAsciiLetterUpper(character), false, false, false, output);
            foreach (var edit in result.Commits)
            {
                if (edit.DeleteBefore > 0) output = output[..(output.Length - Math.Min(edit.DeleteBefore, output.Length))];
                output += edit.Text;
            }
            if (!result.Consumed) output += character;
        }
        return output;
    }

    [Test]
    public static void ParticleHa_AfterEnglishWord()
    {
        // 英単語の最後の子音と は が 1 つの単位 (sha・tha・dha) になっても、英単語 + は に分ける。今までの区切りでは しゃ・てゃ・でゃ になっていた
        foreach (var (typed, expected) in new[] {
            ("soredemedalsha", "それでmedalsは"), ("tsukattepresidentha", "つかってpresidentは"), ("kinouhasnaredha", "きのうはsnaredは"),
            ("atodestraightsha", "あとでstraightsは") })
            Assert.Equal(expected, Type(typed), typed);
    }

    [Test]
    public static void ParticleHa_KeepsJapaneseWords()
    {
        // よく使う日本語の語の中の しゃ は区切らない (dens|は・bus|は にしない)
        foreach (var (typed, expected) in new[] { ("densha", "でんしゃ"), ("shabushabu", "しゃぶしゃぶ"), ("kaisha", "かいしゃ"), ("kinouhadenshaninotta", "きのうはでんしゃにのった") })
            Assert.Equal(expected, Type(typed), typed);
    }

    [Test]
    public static void LongWord_BeatsTwoShortWords()
    {
        // 長い 1 語 (string・glowers) を、短い語の組 (most + ring) や前の日本語を巻き込んだ並び (buglowers) より優先する
        foreach (var (typed, expected) in new[] { ("kyoumostringkamo", "きょうもstringかも"), ("zenbuglowerswo", "ぜんぶglowersを"), ("macOSnoupdate", "macOSのupdate"), ("seeyoulater", "seeyoulater") })
            Assert.Equal(expected, Type(typed), typed);
    }

    [Test]
    public static void Acronym_HeadIsNotReadAsKana()
    {
        // 大文字に大文字が続く略語の頭 (IME の I) は、英語の区間にできるならかなにしない。
        // 辞書に無い略語 (IME) より、頭をかなにして残りを英単語にした区切り (い|ME) の点が高くなり、googleいME になっていた
        foreach (var (typed, expected) in new[] {
            ("IME", "IME"), ("googleIME", "googleIME"), ("theIMEis", "theIMEis"), ("KYOUHA", "KYOUHA"),
            ("kyouhaIMEwotsukau", "きょうはIMEをつかう"), ("AutoIMEnotesuto", "AutoIMEのてすと") })
            Assert.Equal(expected, Type(typed), typed);
    }

    [Test]
    public static void KnownWord_NeedsWordCasing()
    {
        // iTs は its の書き方ではないので、知っている英単語にしない (#351: やばiTsはつやさん になっていた)
        foreach (var (typed, expected) in new[] { ("yabaiTshatuyasann", "やばいTしゃつやさん"), ("Its", "Its"), ("ITS", "ITS"), ("GitHubni", "GitHubに") })
            Assert.Equal(expected, Type(typed), typed);
    }

    [Test]
    public static void DoubledConsonantSokuon_IsBetweenKana()
    {
        // 子音を重ねて打った っ は、前後をかなに挟まれているときだけ (excelとっpt・pythonとっfmpeg にしない)
        foreach (var (typed, expected) in new[] { ("exceltoppt", "excelとppt"), ("pythontoffmpeg", "pythonとffmpeg"), ("mottekita", "もってきた") })
            Assert.Equal(expected, Type(typed), typed);
    }

    [Test]
    public static void ShortEnglishWord_IsNotCutOutOfJapanese()
    {
        // 2 文字の英単語 (be・pa・ma・on・ve・he・go) をローマ字の途中から切り出していた (#2141・#2016・#1908・#1588・#1699・#1377・#1760)。
        // 大文字の略語・付属語を挟んだ英単語 (Xのpost・Goでrewrite) は英語のまま
        foreach (var (typed, expected) in new[] {
            ("subewomotanai", "すべをもたない"), ("ronpa", "ろんぱ"), ("cve", "cve"), ("he-", "へー"), ("USENsama", "USENさま"), ("beepon", "beepおん"), ("meni", "めに"), ("maenogo", "まえのご"),
            ("Xnopost", "Xのpost"), ("AInomodel", "AIのmodel"), ("Goderewrite", "Goでrewrite"), ("jsnocode", "jsのcode"), ("lsshite", "lsして") })
            Assert.Equal(expected, Type(typed), typed);
    }

    [Test]
    public static void ShortEnglishWord_BeforeParticle_IsNotCutOutOfKanaWord()
    {
        // 辞書にないかなの語の頭が、2 文字の英単語 + 付属語 (pa|さ|ちき) に割れていた (#2552)。
        // ローマ字として読めない 2 文字の語 (pc・js) の後ろの付属語は英語のまま
        foreach (var (typed, expected) in new[] {
            ("pasachiki", "ぱさちき"), ("pasachikiwo", "ぱさちきを"), ("pcha", "pcは"), ("jsnocode", "jsのcode") })
            Assert.Equal(expected, Type(typed), typed);
    }

    [Test]
    public static void FileName_AfterJapanese_IsNotJoinedToRomaji()
    {
        // 日本語の後ろの英単語 + 拡張子 (imano|AGENTS.md・imano|readme.txt) を、ローマ字として読める語 + 拡張子として 1 つにまとめていた (#2581)。
        // 英単語が大文字で始まる (kore|README.md) か、頭が助詞で終わるときに区切り、どちらでもない小文字の名前 (tokyo|guide.jp) はまとめたまま。拡張子の前の . は日本語の後ろでも半角のまま。拡張子でない語の前の . は句点のまま
        foreach (var (typed, expected) in new[] {
            ("imanoAGENTS.md", "いまのAGENTS.md"), ("korehaREADME.md", "これはREADME.md"), ("imanoAGENTS.mdnokoto", "いまのAGENTS.mdのこと"),
            ("korehaPython.desune", "これはPython。ですね"), ("llama.cpp", "llama.cpp"),
            ("imanoreadme.txt", "いまのreadme.txt"), ("kinounoconfig.json", "きのうのconfig.json"), ("wakatte.tv", "wakatte.tv"), ("hoge.io", "hoge.io"), ("tokyoguide.jp", "tokyoguide.jp"),
            ("koreREADME.mdnikakanaitona", "これREADME.mdにかかないとな") })
            Assert.Equal(expected, Type(typed), typed);
        // 既知の制限: 境目の手がかりが無い小文字のファイル名 (kinou|readme.txt) は区切れず、kinoureadme.txt のまま (ReadableStemDotSuffixEnd)
    }
}
