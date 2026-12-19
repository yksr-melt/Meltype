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

/// <summary>ライブ変換。</summary>
public static class LiveConversionTests
{
    [Fact]
    public static void LiveKanaTail_OnlyChangesThePreview()
    {
        var k = new Keyboard(live: true);
        k.Settings.KeepLiveKanaTail = true;
        k.Type("kawa");
        Assert.Equal("かわ", k.Showing);
        k.Press(VirtualKeys.Return);
        Assert.Equal("川", k.Host.Document);
        var longer = new Keyboard(live: true);
        longer.Settings.KeepLiveKanaTail = true;
        longer.Type("kawadesu");
        Assert.Equal("川です", longer.Showing);
    }

    [Fact]
    public static void LiveConversion_ConvertsWhileTyping()
    {
        var k = new Keyboard(live: true);
        k.Type("ka");
        Assert.Equal("か", k.Showing, "1 拍はかなのまま (漢字を推測できない)");
        k.Type("wa");
        Assert.Equal("川", k.Showing, "2 拍以上になったら Space を押さなくても漢字で表示");

        k = new Keyboard(live: true);
        k.Type("kyo");
        Assert.Equal("きょ", k.Showing, "拗音は前のかなと合わせて 1 拍 (虚 にしない)");
        k.Type("u");
        Assert.Equal("今日", k.Showing);

        k = new Keyboard(live: true);
        k.Type("pushshita");
        Assert.Equal("pushした", k.Showing, "英単語 + する の活用は、Space の変換と同じくかなのまま");
        k = new Keyboard(live: true);
        k.Type("pythonnara");
        Assert.Equal("pythonなら", k.Showing, "英単語 + 助詞も、Space の変換と同じくかなのまま");

        k = new Keyboard(live: true);
        k.Type("kyouha");
        Assert.Equal("今日は", k.Showing);
        k.Type("google");
        Assert.Equal("今日はgoogle", k.Showing, "英語の部分は変換しない");
        k.Type("dekensaku\n");
        Assert.Equal("今日はgoogleで検索", k.Host.Output.Single());
    }
    [Fact]
    public static void LiveConversion_NextInputUsesWordRegisteredAfterInput()
    {
        // ライブ変換の控えを次の入力に持ち越さないことを確かめる。1 回目の入力の後に登録した語は、次の入力で同じ読みを打てば使う
        // (変換エンジンの答えが記号だけ (にょろ → ～) のときは、Mozc がユーザー辞書の語にした答えでなければかなにする)。
        // 前の文字と学習を変えないために、1 回目は確定せずに Esc で取り消す
        using var directory = new TempDirectory();
        var dictionary = new UserDictionary(directory.File("userdict.txt"), builtIn: false);
        var k = new Keyboard(live: true, converter: new WaveDashConverter(dictionary), userDictionary: dictionary);
        k.Type("nyoro");
        Assert.Equal("にょろ", k.Showing, "ユーザー辞書の語でない記号の答え");
        k.Press(VirtualKeys.Escape);
        Assert.True(dictionary.Add("にょろ", "～") is null, "登録");
        k.Type("nyoro");
        Assert.Equal("～", k.Showing, "次の入力では登録した語");
    }
    /// <summary>Mozc と同じく、ユーザー辞書の語にした答えに印 (UserWord) を付ける。</summary>
    private sealed class WaveDashConverter(UserDictionary dictionary) : TestConverter
    {
        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) =>
            hiragana == "にょろ" ? [new ConversionClause(hiragana, "～") { UserWord = dictionary.Lookup(hiragana).Contains("～") }] : null;
    }
    [Fact]
    public static void LiveConversion_KeepsKanaTypedPartsOutOfLetters()
    {
        var k = new Keyboard(live: true, converter: new LoanwordConverter());
        k.Type("heiro-");
        Assert.Equal("ヘイロー", k.Showing);
        k.Type("\n");
        Assert.Equal("ヘイロー", k.Host.Document);

        k = new Keyboard(live: true, converter: new LoanwordConverter());
        k.Type("thi-shatu");
        Assert.Equal("ティーシャツ", k.Showing);

        k = new Keyboard(live: true, converter: new LoanwordConverter());
        k.Type("heiro-womita");
        Assert.Equal("ヘイローを見た", k.Showing);
    }
    private sealed class LoanwordConverter : TestConverter
    {
        public override string? Convert(string hiragana, string? before) => hiragana switch
        {
            "へいろー" => "Halo",
            "てぃーしゃつ" => "Tシャツ",
            _ => null,
        };

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) => hiragana == "へいろーをみた"
            ? [new("へいろーを", "Haloを"), new("みた", "見た")]
            : base.ConvertClauses(hiragana, before);
    }
    [Fact]
    public static void LiveConversion_SpaceShowsAlternatives()
    {
        var k = new Keyboard(live: true);
        k.Type("kyou ");
        Assert.True(k.Host.View!.Converting, "Space で候補一覧");
        k.Type(" ");
        Assert.Equal("きょう", k.Showing, "次の候補はかなのまま");
        k.Type("\n");
        Assert.Equal("きょう", k.Host.Output.Single());
    }
}
