// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition.Utility;
using Meltype.Input;
using Meltype.Learning;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

/// <summary>「なう」の再生中の曲 (issue #1400) と、「とけい」「じこく」のタイムゾーンの時刻 (issue #1401)。</summary>
public static class NowAndClockTests
{
    [Fact]
    public static void Issue1400_NowPlayingIsOfferedFirst()
    {
        var k = new Keyboard { NowPlayingCandidates = true };
        k.Host.NowPlaying = ("夜に駆ける", "YOASOBI");
        k.Type("nau ");
        var candidates = k.Host.View!.Candidates.ToList();
        var song = candidates.IndexOf("夜に駆ける / YOASOBI");
        var time = candidates.FindIndex(c => c.Contains(':'));
        Assert.True(song >= 0 && time > song, "曲名 / アーティストを時刻より先に: " + string.Join(",", candidates));
        Assert.Equal("なう", candidates[0], "ふつうの変換の候補はそのまま先頭");
        Assert.True(candidates.Contains("夜に駆ける"), "曲名だけも出す");
    }

    [Fact]
    public static void Issue1400_NoSongOrOffKeepsTimes()
    {
        var none = new Keyboard { NowPlayingCandidates = true };
        none.Type("nau ");
        Assert.True(none.Host.View!.Candidates.Any(c => c.Contains(':')), "再生中の曲が無ければ今までどおり時刻");
        var off = new Keyboard();
        off.Host.NowPlaying = ("曲", "人");
        off.Type("nau ");
        Assert.True(!off.Host.View!.Candidates.Any(c => c.Contains('曲')), "OFF なら曲を読まない");
        var ima = new Keyboard { NowPlayingCandidates = true };
        ima.Host.NowPlaying = ("曲", "人");
        ima.Type("ima ");
        Assert.True(!ima.Host.View!.Candidates.Any(c => c.Contains("曲 /")), "いま には曲を出さない");
    }

    [Fact]
    public static void Issue1400_ArtistUnknownShowsTitle()
    {
        var k = new Keyboard { NowPlayingCandidates = true };
        k.Host.NowPlaying = ("ラジオ番組", "");
        k.Type("nau ");
        Assert.True(k.Host.View!.Candidates.Contains("ラジオ番組") && !k.Host.View.Candidates.Any(c => c.StartsWith("ラジオ番組 /", StringComparison.Ordinal)), "アーティストが無ければ曲名だけ (/ を付けない)");
    }

    [Fact]
    public static void SongWithControlCharactersIsNotOffered()
    {
        // 曲名は Web ページなどが決められる。改行・ESC・行の区切りの入った曲名は、確定すると入力欄や端末に届くので出さない
        foreach (var title in (string[])["曲\n名", "曲\u001b[2J", "曲\u0085名", "曲\u2028名"])
        {
            var k = new Keyboard { NowPlayingCandidates = true };
            k.Host.NowPlaying = (title, "人");
            k.Type("nau ");
            Assert.True(!k.Host.View!.Candidates.Any(c => c.Contains('曲')), $"{title.Length} 文字の曲名: " + string.Join(",", k.Host.View.Candidates));
        }
        var artist = new Keyboard { NowPlayingCandidates = true };
        artist.Host.NowPlaying = ("曲", "人\r\n");
        artist.Type("nau ");
        Assert.True(artist.Host.View!.Candidates.Contains("曲 / 人"), "末尾の改行は前後の空白として除く: " + string.Join(",", artist.Host.View.Candidates));
        var bad = new Keyboard { NowPlayingCandidates = true };
        bad.Host.NowPlaying = ("曲", "人\u001b名");
        bad.Type("nau ");
        Assert.True(bad.Host.View!.Candidates.Contains("曲") && !bad.Host.View.Candidates.Any(c => c.Contains('人')), "出せないアーティストは付けない: " + string.Join(",", bad.Host.View.Candidates));
        var tooLong = new Keyboard { NowPlayingCandidates = true };
        tooLong.Host.NowPlaying = (new string('曲', 257), "");
        tooLong.Type("nau ");
        Assert.True(!tooLong.Host.View!.Candidates.Any(c => c.Contains('曲')), "長すぎる曲名は出さない");
    }

    [Fact]
    public static void SongWithEmojiIsOffered()
    {
        // ZWJ・異体字セレクタ・国旗のタグ文字 (書式文字) を含む絵文字の曲名は、そのまま出す
        const string title = "家族👨‍👩‍👧 ❤️ 🏴󠁧󠁢󠁥󠁮󠁧󠁿";
        var k = new Keyboard { NowPlayingCandidates = true };
        k.Host.NowPlaying = (title, "é");
        k.Type("nau ");
        Assert.True(k.Host.View!.Candidates.Contains($"{title} / é"), string.Join(",", k.Host.View.Candidates));
    }





    [Fact]
    public static void Issue1400_ChosenSongIsNotLearned()
    {
        // 選んだ曲は学習しない (次の「なう」で前の曲が最初に出ないように)
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history) { NowPlayingCandidates = true };
        k.Host.NowPlaying = ("夜に駆ける", "YOASOBI");
        k.Type("nau ");
        var index = k.Host.View!.Candidates.ToList().IndexOf("夜に駆ける");
        Assert.True(index > 0, string.Join(",", k.Host.View.Candidates));
        for (var i = 0; i < index; i++) k.Press(VirtualKeys.Space);
        k.Press(VirtualKeys.Return);
        Assert.Equal("夜に駆ける", k.Host.Document);
        Assert.Equal(null, history.Get("なう"), "学習しない");
    }

    [Fact]
    public static void Issue1401_DefaultUsesLocalNow()
    {
        var k = new Keyboard(now: () => new DateTime(2026, 11, 2, 14, 7, 0));
        k.Type("tokei ");
        Assert.True(k.Host.View!.Candidates.Contains("14:07"), "既定はこの PC の時刻");
        Assert.True(!k.Host.View.Candidates.Any(c => c.Contains('(')), "この PC のタイムゾーンならタイムゾーンの名前を付けない");
    }
}
