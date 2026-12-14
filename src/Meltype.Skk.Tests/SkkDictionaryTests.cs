// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk.Tests;

public class SkkDictionaryTests
{
    private static string[] Texts(IReadOnlyList<Candidate> candidates) => [.. candidates.Select(c => c.Text)];

    [Fact]
    public void EucJp辞書_okuriNasiの候補を辞書の順に引ける()
    {
        var dictionary = TestDictionaries.LoadEucJp();

        Assert.Equal(["橋", "箸", "端"], Texts(dictionary.Lookup("はし", okuriAri: false)));
    }

    [Fact]
    public void EucJp辞書_同じ見出しの2行目の候補は重複を除いて末尾に足す()
    {
        var dictionary = TestDictionaries.LoadEucJp();

        Assert.Equal(["漢字", "感じ", "幹事", "監事"], Texts(dictionary.Lookup("かんじ", okuriAri: false)));
    }

    [Fact]
    public void EucJp辞書_セミコロン以降は注釈になる()
    {
        var dictionary = TestDictionaries.LoadEucJp();

        Assert.Equal(new Candidate("貴社", "御社"), dictionary.Lookup("きしゃ", okuriAri: false)[2]);
        Assert.Equal(new Candidate("記者", null), dictionary.Lookup("きしゃ", okuriAri: false)[0]);
    }

    [Fact]
    public void EucJp辞書_okuriAriは送り仮名の頭文字付きの見出しで引け_送り仮名ごとの候補は読み飛ばす()
    {
        var dictionary = TestDictionaries.LoadEucJp();

        Assert.Equal(["大", "多"], Texts(dictionary.Lookup("おおk", okuriAri: true)));
        Assert.Equal(["書", "描", "掻"], Texts(dictionary.Lookup("かk", okuriAri: true)));
    }

    [Fact]
    public void EucJp辞書_okuriAriとokuriNasiの索引は分かれている()
    {
        var dictionary = TestDictionaries.LoadEucJp();

        Assert.Empty(dictionary.Lookup("おおk", okuriAri: false));
        Assert.Empty(dictionary.Lookup("はし", okuriAri: true));
        Assert.Equal(4, dictionary.OkuriAri.Count);
        Assert.Equal(3, dictionary.OkuriNasi.Count);
    }

    [Fact]
    public void Utf8辞書_そのまま読める()
    {
        var dictionary = TestDictionaries.LoadUtf8(
            ";; okuri-ari entries.",
            "みじかi /短/",
            ";; okuri-nasi entries.",
            "にほん /日本/二本/");

        Assert.Equal(["日本", "二本"], Texts(dictionary.Lookup("にほん", okuriAri: false)));
        Assert.Equal(["短"], Texts(dictionary.Lookup("みじかi", okuriAri: true)));
    }

    [Fact]
    public void 区切りの行が無い辞書_okuriNasiとして読む()
    {
        var dictionary = TestDictionaries.LoadUtf8("にほん /日本/");

        Assert.Equal(["日本"], Texts(dictionary.Lookup("にほん", okuriAri: false)));
    }

    [Fact]
    public void 候補の無い行や空行_読み飛ばす()
    {
        var dictionary = TestDictionaries.LoadUtf8("", "こわれた", "にほん /日本/", "\r");

        Assert.Single(dictionary.OkuriNasi);
    }
}
