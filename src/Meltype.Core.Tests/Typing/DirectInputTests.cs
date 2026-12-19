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

/// <summary>英数 (直接入力) で打ち始めた語の判定。</summary>
public static class DirectInputTests
{
    [Fact]
    public static void DirectMode_RomajiSwitchesBackToJapanese()
    {
        var k = new Keyboard(direct: true, directAutoDetect: true);
        k.Type("konnnichiha");
        Assert.True(!k.Direct, "ローマ字だと分かったら日本語入力に戻る");
        Assert.Equal("こんにちは", k.Showing, "判定中に打った英字も変換ボックスに入る");
        Assert.Empty(k.Host.Output);
        AssertSentThenErased(k.Host.Events);
    }
    [Fact]
    public static void DirectMode_LongVowelAfterAnEnglishWordCanStillBeJapanese()
    {
        foreach (var (keys, expected) in new[]
        {
            ("tore-", "とれー"),
            ("tore-ninngu", "とれーにんぐ"),
            ("tore-na-", "とれーなー"),
            ("tore-do", "とれーど"),
            ("tore-sa-", "とれーさー"),
            ("tore-ra-", "とれーらー"),
            // ぐらにゅらー と読めるが、今まで変換に入っていた にゅ まで英字に残さない。
            ("guranyura-", "guraにゅらー"),
        })
        {
            var k = new Keyboard(direct: true, directAutoDetect: true);
            k.Type(keys + "\n");
            Assert.Equal(expected, k.Host.Document, keys);
        }
    }
    [Fact]
    public static void DirectMode_LongVowelDashSwitchesToJapanese()
    {
        // 英数状態で ro-maji と打つと、- の時点で英語として出してしまっていた (ローマ字 が打てない)。
        var k = new Keyboard(direct: true, directAutoDetect: true);
        k.Type("ro-maji");
        Assert.True(!k.Direct, "母音の後の - (長音) で日本語に戻る");
        Assert.Equal("ろーまじ", k.Showing);
        Assert.Equal(2, k.Host.Events.Count(e => e.StartsWith("down:", StringComparison.Ordinal)), "- の前の ro だけ送っていた (- は送らない)");
        AssertSentThenErased(k.Host.Events);

        // 英語の接頭辞 (e-) の後は - の後ろで決める: e-mail・co-op は英語、e-me-ru は日本語
        foreach (var word in new[] { "e-mail ", "co-op ", "re-do " })
        {
            k = new Keyboard(direct: true, directAutoDetect: true);
            k.Type(word);
            Assert.True(k.Direct, word + "は英数のまま");
        }
        // 2 文字の英単語 (up) でも、続きがローマ字なら日本語 (upa- → うぱー)。打ち終われば英語のまま。
        k = new Keyboard(direct: true, directAutoDetect: true);
        k.Type("upa-");
        Assert.Equal("うぱー", k.Showing ?? "(なし)");
        k = new Keyboard(direct: true, directAutoDetect: true);
        k.Type("up ");
        Assert.True(k.Direct, "up + Space は英数のまま");
        k = new Keyboard(direct: true, directAutoDetect: true);
        k.Type("e-me-ru");
        Assert.True(!k.Direct, "e-me-ru は日本語に戻る");
        Assert.Equal("えーめーる", k.Showing);
    }
    /// <summary>判定を待たずにアプリへ送った英字 (down) を、ローマ字と分かった時点で同じ数だけ BackSpace で消している。</summary>
    private static void AssertSentThenErased(List<string> events)
    {
        var downs = events.Count(e => e.StartsWith("down:", StringComparison.Ordinal));
        Assert.True(downs > 0, "判定を待たずに英字を送っている");
        var bs = events.FindIndex(e => e.StartsWith("bs:", StringComparison.Ordinal));
        Assert.Equal($"bs:{downs}", bs < 0 ? "(なし)" : events[bs], "送った英字を消す");
        Assert.True(events.FindLastIndex(e => e.StartsWith("down:", StringComparison.Ordinal)) < bs, "送った後に消す");
    }
    [Fact]
    public static void DirectMode_EnglishIsSentWithoutWaiting()
    {
        // 英数状態で打った英字が、判定 (ローマ字かどうか) が終わるまで出てこなかった。
        // can・game・today のようにローマ字としても読める語は、Space を押すまで丸ごと出なかった。
        foreach (var word in new[] { "can", "game", "today", "hello" })
        {
            var k = new Keyboard(direct: true, directAutoDetect: true);
            k.Type(word);
            Assert.Equal(string.Join(",", word.ToCharArray()), Letters(k.Host.Events), $"{word}: 打ったそばから送る (英語と決まった後は素通し)");
            k.Type(" ");
            Assert.True(k.Direct, $"{word}: 英数のまま");
            Assert.True(!k.Host.Events.Any(e => e.StartsWith("bs:", StringComparison.Ordinal)), $"{word}: 英語なら消さない");
        }
    }
    [Fact]
    public static void DirectMode_EnglishPassesThroughInOrder()
    {
        var k = new Keyboard(direct: true, directAutoDetect: true);
        k.Type("hello world");
        Assert.True(k.Direct, "英語なら英数のまま");
        Assert.True(k.Showing is null, "変換ボックスは出さない");
        Assert.Equal("h,e,l,l,o, ,w,o,r,l,d", Letters(k.Host.Events), "保留した分も素通しした分も、打った順番どおりに届く");
    }
    private static string Letters(List<string> events)
    {
        // 再生した押下 (down) と素通しした押下 (passed) を順に並べる。キーアップは数えない。
        return string.Join(",", events
            .Select(e => e.Split(':'))
            .Where(p => p[0] is "down" or "passed")
            .Select(p => System.Convert.ToInt32(p[1], 16))
            .Select(vk => vk == 0x20 ? " " : char.ToLowerInvariant((char)vk).ToString()));
    }
    [Fact]
    public static void DirectMode_IdleReleasesHeldKeys()
    {
        var k = new Keyboard(direct: true, directAutoDetect: true);
        k.Type("ka");
        Assert.Equal(2, k.Host.Events.Count(e => e.StartsWith("down:", StringComparison.Ordinal)), "判定中でも打った英字はすぐ送る");
        Assert.True(k.CapturesLetters, "判定中は打鍵を受け取る");
        k.Wait(1000);
        k.Type("n");
        Assert.True(!k.Host.Events.Any(e => e.StartsWith("bs:", StringComparison.Ordinal)), "しばらく打たなければ英語とみなす (消さない)");
        Assert.Equal("kan", k.Host.Document);
        Assert.True(!k.CapturesLetters, "判定をやめたら横取りもやめる");
    }
    [Fact]
    public static void DirectMode_ShiftAfterHeldWordReachesApp()
    {
        // 英数状態で英字を打った直後に押した Shift がアプリに届かず、(bow) の ) が Shift なしの 0 になっていた。
        var k = new Keyboard(direct: true, directAutoDetect: true);
        k.Type("bow");
        Assert.True(k.CapturesLetters, "bow はまだ判定中");
        k.Key(VirtualKeys.LShift);
        k.Press(0x39); // JIS 配列の Shift+9 は )
        k.Key(VirtualKeys.LShift, up: true);
        Assert.Equal("bow)", k.Host.Document, "Shift と一緒のキーは ) のままアプリに届く");
        Assert.True(!k.Captured, "判定をやめたら受け取らない");
    }

    // #839
    [Fact]
    public static void EnglishFirstInput()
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

    // #2219
    [Fact]
    public static void DirectModeConvertsFromTheFirstKey()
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

    // #2219
    [Fact]
    public static void DirectModeKeepsEnglishWordsWhileTyping()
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

    // #2219
    [Fact]
    public static void DirectModeKeepsEnglishAfterAPause()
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

    // #2219
    [Fact]
    public static void DirectModeAllowsExplicitSwitchAfterEnglishVerdict()
    {
        var k = new Keyboard(direct: true, directAutoDetect: true);
        k.Type("temo");
        k.Press(ToggleShortcut.Hankaku);
        Assert.True(!k.Direct, "半角/全角 で日本語になる");
        Assert.Equal("temo", k.Host.Document, "すでに入力した英字はそのまま");
    }

    // #2219
    [Fact]
    public static void DirectModeDetectsJapaneseAfterPunctuation()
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

    // #2219
    [Fact]
    public static void DirectModeKeepsJapaneseDictionaryMatches()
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
}
