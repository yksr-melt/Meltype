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

/// <summary>変換ボックスの表示 (打ったキー・候補の注記と意味)。</summary>
public static class PresentationTests
{
    [Fact]
    public static void TypedKeys_ShownWhenEnabled()
    {
        // #224: 設定「打ったキーを表示」が ON なら、変換ボックスに打ったキーを渡す (変換中も)
        var k = new Keyboard(typedKeys: Meltype.Config.TypedKeysStyle.Keys);
        k.Type("kyouha");
        Assert.Equal("kyouha", k.Host.View!.Typed);
        k.Type(" ");
        Assert.True(k.Host.View!.Converting, "変換中");
        Assert.Equal("kyouha", k.Host.View!.Typed, "変換中も打ったキーを出す");
        var off = new Keyboard();
        off.Type("kyouha");
        Assert.True(off.Host.View!.Typed is null, "OFF なら出さない");
    }
    [Fact]
    public static void TypedKeys_KanaShowsReadingBeforeKanji()
    {
        // 「漢字変換前」は、英日に分けたあと・漢字にする前の形を出す (漢字になっても読みを確かめられる)
        var k = new Keyboard(typedKeys: Meltype.Config.TypedKeysStyle.Kana);
        k.Type("kyouha ");
        Assert.True(k.Host.View!.Converting, "変換中");
        Assert.Equal("きょうは", k.Host.View!.Typed, k.Host.View!.Text);
        // 表示と同じなら出さない (かなのまま・語末の n・記号と数字だけ)
        foreach (var keys in new[] { "kyouha", "hon", "hon ", "---", "2026-11-25" })
        {
            var same = new Keyboard(typedKeys: Meltype.Config.TypedKeysStyle.Kana);
            same.Type(keys);
            Assert.True(same.Host.View!.Typed is null, $"{keys}: {same.Host.View.Text} に {same.Host.View.Typed}");
        }
        // 区切りの別案・語末の n も、今の変換が使っている読みで出す
        foreach (var (keys, typed) in new[]
        {
            ("bottoshuuseisita  ", null),
            ("bottoshuuseisita   ", "ぼっとしゅうせいした"),
            ("hon  ", "ほん"),
        })
        {
            var reading = new Keyboard(typedKeys: Meltype.Config.TypedKeysStyle.Kana);
            reading.Type(keys);
            Assert.Equal(typed, reading.Host.View!.Typed, $"{keys}: {reading.Host.View.Text}");
        }
    }
    [Fact]
    public static void CandidateMeaning_FromTranslations()
    {
        // 候補で止まったら意味を出す (同音異義語の手がかり)
        var translations = TranslationDictionary.Load();
        Assert.Equal("bridge", translations.Meaning("橋"));
        Assert.Equal("chopsticks", translations.Meaning("箸を"), "助詞が付いても");
        Assert.Equal(null, translations.Meaning("はし"), "かなだけの候補には出さない");
        Assert.Null(translations.Meaning("bridge"));
    }
    [Fact]
    public static void CandidateMeaning_Japanese()
    {
        // 日本語の意味 (ウィクショナリー)。読みで意味を選ぶ、活用した形・助詞付きでも引ける
        var meanings = MeaningDictionary.Load();
        Assert.True(meanings.Lookup("箸を", "はしを")?.Contains("食器") == true, "箸を → 食器の一種");
        Assert.True(meanings.Lookup("橋", "はし")?.Contains("渡る") == true, "はし と読んだ 橋");
        Assert.True(meanings.Lookup("橋", "きょう")?.StartsWith("中脳", StringComparison.Ordinal) == true, "きょう と読んだ 橋 は脳橋の意味");
        Assert.True(meanings.Lookup("持って", "もって") is not null, "活用した形 (持って → 持つ)");
        Assert.True(meanings.Lookup("美しかった", "うつくしかった") is not null, "い形容詞の活用");
        Assert.Equal(null, meanings.Lookup("はし", "はし"), "かなだけの候補には出さない");
    }
    [Fact]
    public static void CandidateNotes_SessionJsonKeepsDisplayText()
    {
        // Core 内は Enum で保持し、Native 向け JSON だけで表示文字列にする。
        var view = new CompositionView("@", ["@", "＠", "river", "川"], 0, true, "",
            Notes: [CandidateNote.HalfWidth, CandidateNote.FullWidth, CandidateNote.Translation, CandidateNote.None]);
        using var json = System.Text.Json.JsonDocument.Parse(new SessionResult(true, [], view).ToJson(null, null));
        var notes = json.RootElement.GetProperty("view").GetProperty("candidates").GetProperty("notes");
        Assert.Equal(4, notes.GetArrayLength());
        Assert.Equal("半角", notes[0].GetString());
        Assert.Equal("全角", notes[1].GetString());
        Assert.Equal("英訳", notes[2].GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, notes[3].ValueKind);

        using var unlabelled = System.Text.Json.JsonDocument.Parse(new SessionResult(true, [], view with { Notes = null }).ToJson(null, null));
        var emptyNotes = unlabelled.RootElement.GetProperty("view").GetProperty("candidates").GetProperty("notes");
        Assert.Equal(4, emptyNotes.GetArrayLength());
        Assert.True(emptyNotes.EnumerateArray().All(n => n.ValueKind == System.Text.Json.JsonValueKind.Null), "注記リストが無ければ各候補の注記は null");
    }
    [Fact]
    public static void CandidateNotes_InvalidValueIsRejected()
    {
        try
        {
            ((CandidateNote)(-1)).ToDisplayText();
        }
        catch (ArgumentOutOfRangeException)
        {
            return;
        }
        Assert.Fail("未定義の注記を表示時に受け入れない");
    }
}
