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

/// <summary>変換中のキー (文節の移動・番号キー・候補の送り・続けて打つ)。</summary>
public static class ConvertingKeysTests
{
    [Fact]
    public static void PartialCommit_RestUsesTheLearnedChoiceFromTheNextKey()
    {
        // Shift+Enter で選び直した文節まで確定すると、学習は応答の後にするので、同じ応答の残りの文節は学習する前の答え。
        // 次の打鍵 (Enter) からは学習した答えになる (学習する前のライブ変換の控えを使わない)
        var converter = new SplitConverter(new() { ["はしをはしを"] = [new("はしを", "橋を"), new("はしを", "橋を")], ["はしを"] = [new("はしを", "橋を")] });
        var k = new Keyboard(live: true, converter: converter, moreCandidates: reading => reading == "はしを" ? ["橋を", "箸を"] : []) { PartialCommit = true };
        k.Type("hashiwohashiwo ");
        Assert.Equal("橋を|橋を", string.Join("|", k.Host.View!.Clauses!));
        Assert.Equal(0, k.Host.View.SelectedClause);
        k.SelectCandidate(k.Host.View.Candidates.ToList().IndexOf("箸を"));
        k.TypeKeys((VirtualKeys.Return, true));
        Assert.Equal("箸を", k.Host.Document);
        Assert.Equal("橋を", k.Showing, "同じ応答の残りの文節は、学習する前の答え");
        k.Type("\n");
        Assert.Equal("箸を箸を", k.Host.Document, "次の打鍵からは学習した答え");
    }

    [Fact]
    public static void Emoji_AreLastAndReachedByUp()
    {
        // #133: 絵文字・顔文字は候補の最後に逆順でまとめる。変換してすぐ ↑ で、いちばんよく使う絵文字 (えがお → 😊) になる
        var k = new Keyboard();
        k.Type("egao ");
        var view = k.Host.View!;
        Assert.Equal("😊", view.Candidates[^1], string.Join(" ", view.Candidates));
        var firstEmoji = view.Candidates.ToList().FindIndex(c => c is "😊" or "😄" or "(^^)" or "😀");
        Assert.True(firstEmoji > view.Candidates.ToList().IndexOf("エガオ"), "絵文字はカタカナより後ろ: " + string.Join(" ", view.Candidates));
        k.Press(VirtualKeys.Up);
        Assert.Equal("😊", k.Showing);
        k.Press(VirtualKeys.Up);
        Assert.Equal("😄", k.Showing);
    }
    [Fact]
    public static void ShiftSpace_DuringConversion_GoesBack()
    {
        // #140: 変換中の Shift+Space は前の候補へ (Space と同じに進んでいた)
        var k = new Keyboard();
        k.Type("kawa ");
        k.Press(VirtualKeys.Space);
        k.Press(VirtualKeys.Space);
        Assert.Equal(2, k.Host.View!.SelectedIndex);
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Space);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.Equal(1, k.Host.View!.SelectedIndex);
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Space);
        k.Press(VirtualKeys.Space);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.Equal(k.Host.View!.Candidates.Count - 1, k.Host.View!.SelectedIndex, "先頭から戻ると最後の候補へ");
    }
    [Fact]
    public static void DigitKey_SelectsCandidateByNumber()
    {
        // #35: 変換中に候補の番号 (1〜9) を押すと、その候補を選ぶ (打った数字が入るのではなく)。
        var k = new Keyboard();
        k.Type("kawa ");
        var view = k.Host.View!;
        Assert.True(view.Converting && view.Candidates.Count >= 2, "候補の一覧が出る");
        var second = view.Candidates[1];
        k.Press('2');
        Assert.Equal(second, k.Host.Document);
        Assert.True(!k.Captured, "最後の文節を番号で選んだら確定する");
    }
    [Fact]
    public static void DigitKey_MovesToNextClause()
    {
        var k = new Keyboard();
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        var first = k.Host.View!.Candidates;
        k.Press('2');
        var view = k.Host.View!;
        Assert.True(view.Converting, "途中の文節なら確定せずに次の文節へ");
        Assert.Equal(1, view.SelectedClause);
        Assert.Equal(first[1], view.Clauses![0]);
        Assert.Empty(k.Host.Output);
    }
    [Fact]
    public static void DigitKey_WithoutCandidateTypesDigit()
    {
        // 候補の数ちょうど (最後の候補) は選べて、その次の番号 (候補の無い番号) は打った数字になる (境界を必ず確かめる)。
        // 辞書に無い読み (ぞぞぞ) にして、候補を ひらがな・カタカナ・半角カタカナ・打ったままの英字・全角の英字 に決める
        // (辞書の語が増えても候補の数が変わらないように)
        var k = new Keyboard();
        k.Type("zozozo ");
        var candidates = k.Host.View!.Candidates;
        var count = candidates.Count;
        Assert.Equal("ぞぞぞ,ゾゾゾ,ｿﾞｿﾞｿﾞ,zozozo,ｚｏｚｏｚｏ", string.Join(",", candidates));
        k.Press('0' + count);
        Assert.Equal(candidates[^1], k.Host.Document, "最後の番号は最後の候補");

        k = new Keyboard();
        k.Type("zozozo ");
        var digit = (char)('0' + count + 1);
        k.Press(digit);
        Assert.True(k.Host.Document.EndsWith(digit) || k.Showing == digit.ToString(), "番号の無い数字は普通に打った数字: " + k.Host.Document + " / " + k.Showing);
    }
    [Fact]
    public static void KanaInput_DigitRowKeyTypesKana_WhileConverting()
    {
        // かな入力では数字の段のキーは ぬふあうえおやゆよ。変換中に打っても番号で選ばず、今の候補で確定して打ったかなを入れる。
        var k = new Keyboard { Kana = true };
        k.TypeKanaKeys("tu");
        k.Press(VirtualKeys.Space);
        var current = k.Host.View!.Clauses![0];
        k.Press(0x33);
        Assert.Equal(current, k.Host.Document, "今の候補で確定する");
        Assert.Equal("あ", k.Showing, "3 のキーは あ");
    }
    [Fact]
    public static void KanaInput_WoAtStart()
    {
        // Issue #2703: JIS かな入力の を (Shift+0) は、打ち始めでも入る。途中の を は今までどおり
        var k = new Keyboard { Kana = true };
        k.Key(VirtualKeys.LShift);
        k.Press(0x30);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.Equal("を", k.Showing);
        var after = new Keyboard { Kana = true };
        after.TypeKanaKeys("t");
        after.Key(VirtualKeys.LShift);
        after.Press(0x30);
        after.Key(VirtualKeys.LShift, up: true);
        Assert.Equal("かを", after.Showing);
    }
    [Fact]
    public static void KanaInput_NumpadSelectsCandidateByNumber()
    {
        // かな入力でも、テンキーの数字なら候補の番号で選べる。
        var k = new Keyboard { Kana = true };
        k.TypeKanaKeys("tu");
        k.Press(VirtualKeys.Space);
        var view = k.Host.View!;
        Assert.True(view.Converting && view.Candidates.Count >= 2, "候補の一覧が出る");
        var second = view.Candidates[1];
        k.Press(0x62);
        Assert.Equal(second, k.Host.Document);
        Assert.True(!k.Captured, "最後の文節を番号で選んだら確定する");
    }
    [Fact]
    public static void ConvertKey_ConvertsInputAndCyclesCandidates()
    {
        var k = new Keyboard();
        k.Type("hashi");
        k.Press(VirtualKeys.Convert);
        Assert.True(k.Host.View?.Converting == true, "変換キーで入力中の文字を変換する");
        var first = k.Showing;
        k.Press(VirtualKeys.Convert);
        Assert.True(k.Showing != first, "変換キーで次の候補に進む");
        var selected = k.Showing;
        k.Press(VirtualKeys.Return);
        Assert.Equal(selected, k.Host.Document);
    }
    [Fact]
    public static void Clauses_SelectWithArrowsAndConvertEach()
    {
        var k = new Keyboard();
        k.Type("nihongowokaku ");
        Assert.Equal("日本語を|書く", string.Join("|", k.Host.View!.Clauses!), "Space で文節に区切って変換");
        Assert.Equal(0, k.Host.View.SelectedClause, "最初は先頭の文節を選択");
        k.Press(VirtualKeys.Right);
        Assert.Equal(1, k.Host.View.SelectedClause, "→ で次の文節");
        k.Type(" ");
        Assert.Equal("日本語を|かく", string.Join("|", k.Host.View.Clauses!), "Space で選択中の文節だけ次の候補");
        k.Press(VirtualKeys.Left);
        Assert.Equal(0, k.Host.View.SelectedClause, "← で前の文節");
        k.Type("\n");
        Assert.Equal("日本語をかく", k.Host.Output.Single());
    }
    [Fact]
    public static void ConversionStartsAtTheFirstOrLastClause()
    {
        foreach (var last in new[] { false, true })
            foreach (var key in new[] { "space", "shift-space", "tab", "convert", "down", "left", "right" })
            {
                var converter = new SplitConverter(new Dictionary<string, ConversionClause[]>
                {
                    ["きょうはてんきがいいから"] = [new("きょうは", "今日は"), new("てんきが", "天気が"), new("いいから", "いいから")],
                });
                var k = new Keyboard(converter: converter, tabConversion: true) { ConversionStartsAtLastClause = last };
                k.Type("kyouhatenkigaiikara");
                if (key == "shift-space") k.Key(VirtualKeys.LShift);
                k.Press(key switch
                {
                    "tab" => VirtualKeys.Tab,
                    "convert" => VirtualKeys.Convert,
                    "down" => VirtualKeys.Down,
                    "left" => VirtualKeys.Left,
                    "right" => VirtualKeys.Right,
                    _ => VirtualKeys.Space,
                });
                if (key == "shift-space") k.Key(VirtualKeys.LShift, up: true);
                var view = k.Host.View!;
                Assert.Equal("今日は|天気が|いいから", string.Join("|", view.Clauses!), $"{key} {last}");
                var expected = key switch { "left" => 2, "right" => 0, _ => last ? 2 : 0 };
                Assert.Equal(expected, view.SelectedClause, $"{key} {last}");
            }
    }
    [Fact]
    public static void Arrows_BeforeSpace_EnterClauseSelection()
    {
        // 報告: 矢印キーで文節を選ぼうとすると確定してしまう → 変換前でも矢印で文節の選択に入る。
        var k = new Keyboard();
        k.Type("tanniwotoru");
        k.Press(VirtualKeys.Left);
        Assert.True(k.Host.View!.Converting, "← で文節の選択に入る (確定しない)");
        Assert.Empty(k.Host.Output);
        Assert.Equal(1, k.Host.View.SelectedClause, "← なら最後の文節から");
        k.Press(VirtualKeys.Left);
        Assert.Equal(0, k.Host.View.SelectedClause);
        k.Type(" ");
        k.Type("\n");
        Assert.Equal("たんいを取る", k.Host.Output.Single(), "選んだ文節だけ候補が変わる");
        var right = new Keyboard();
        right.Type("tanniwotoru");
        right.Press(VirtualKeys.Right);
        Assert.True(right.Host.View!.Converting, "→ でも変換を始める");
        Assert.Equal(0, right.Host.View.SelectedClause, "→ なら先頭の文節から");

        foreach (var key in new[] { VirtualKeys.Up, VirtualKeys.Down })
        {
            var arrow = new Keyboard();
            arrow.Type("tanniwotoru");
            arrow.Press(key);
            Assert.True(arrow.Host.View?.Converting == true, $"矢印キーで変換: {key}");
            Assert.Equal(2, arrow.Host.View!.Clauses!.Count, $"文節数: {key}");
            Assert.Equal("取る", arrow.Host.View.Clauses[1], $"後ろの文節は変えない: {key}");
            Assert.Equal(0, arrow.Host.View.SelectedClause, $"先頭の文節を選ぶ: {key}");
            if (key == VirtualKeys.Up)
            {
                Assert.True(arrow.Host.View.Candidates.Count > 1, "前の候補がある");
                Assert.Equal(arrow.Host.View.Candidates.Count - 1, arrow.Host.View.SelectedIndex, "↑ は先頭の文節の前の候補を選ぶ");
            }
            else
                Assert.Equal("単位を", arrow.Host.View.Clauses[0], "↓ は最初の候補を選ぶ");
        }
    }
    [Fact]
    public static void Space_ConvertsThenCyclesCandidates()
    {
        var k = new Keyboard();
        k.Type("kyou ");
        Assert.Equal("今日", k.Showing);
        Assert.True(k.Host.View!.Converting, "変換中");
        k.Type(" ");
        Assert.Equal("きょう", k.Showing, "もう一度 Space で次の候補");
        k.Type(" ");
        Assert.Equal("キョウ", k.Showing);
        k.Type(" ");
        Assert.Equal("ｷｮｳ", k.Showing, "半角カタカナも候補に出す");
        k.Type("\n");
        Assert.Equal("ｷｮｳ", k.Host.Output.Single());
    }
    [Fact]
    public static void TypingAfterConversion_CommitsAndStartsNew()
    {
        var k = new Keyboard();
        k.Type("nihongo wo");
        Assert.Equal("日本語", k.Host.Output.Single(), "変換中に次の文字を打つと確定");
        Assert.Equal("を", k.Showing);
    }
    [Fact]
    public static void ContinueAfterConversion_KeepsTheConvertedPartComposing()
    {
        // #123: 設定を ON にすると、Space で変換したあとに続けて打っても確定せず、続けて打った文字と一緒に変換ボックスに残る
        var k = new Keyboard(converter: new KyouhaConverter()) { ContinueAfterConversion = true };
        k.Type("kyou ");
        Assert.Equal("今日", k.Showing);
        k.Type("ha");
        Assert.Equal(0, k.Host.Output.Count, "確定しない");
        Assert.Equal("きょうは", k.Showing);
        k.Type(" \n");
        Assert.Equal("今日は", k.Host.Document);

        // 選んでいた候補 (キョウ) は、続けて打ったあとにもう一度変換しても使う
        k = new Keyboard(converter: new KyouhaConverter()) { ContinueAfterConversion = true };
        k.Type("kyou ");
        var index = k.Host.View!.Candidates.ToList().IndexOf("キョウ");
        Assert.True(index > 0, string.Join(" ", k.Host.View!.Candidates));
        for (var i = 0; i < index; i++) k.Press(VirtualKeys.Space);
        Assert.Equal("キョウ", k.Showing);
        k.Type("ha ");
        Assert.Equal("キョウは", k.Showing);
        k.Press(VirtualKeys.Return);
        Assert.Equal("キョウは", k.Host.Document);

        // 既定 (OFF) は今までどおり、変換した部分を確定してから続きを打つ
        var normal = new Keyboard(converter: new KyouhaConverter());
        Assert.True(!new Meltype.Config.Settings().ContinueAfterConversion, "既定で OFF");
        normal.Type("kyou ha");
        Assert.Equal("今日", string.Concat(normal.Host.Output));
    }

    [Fact]
    public static void Issue833_ConvertKeyOnEnglishTenOffersKana()
    {
        // 英字で見えている TEN も、変換キーで てん の候補が出る (HOGE → ほげ と同じ)
        var k = new Keyboard();
        k.Type("TEN");
        k.Press(VirtualKeys.Convert);
        Assert.True(k.Host.View?.Candidates.Contains("てん") == true, "てん が候補に: " + string.Join(",", k.Host.View?.Candidates ?? []));
        Assert.Equal("てん", k.Showing, "日本語を最初に");
    }

    [Fact]
    public static void Issue670_EscRevertsOnlyTheSelectedClause()
    {
        var k = new Keyboard { EscRevertsSelectedClause = true };
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        Assert.Equal("単位を取る", string.Concat(k.Host.View!.Clauses!), "文節に分かれて変換");
        k.Press(VirtualKeys.Escape);
        Assert.True(k.Host.View!.Converting, "変換は続く");
        Assert.Equal("たんいを取る", string.Concat(k.Host.View!.Clauses!), "選んでいる文節だけひらがなに");
        k.Press(VirtualKeys.Escape);
        Assert.True(!k.Host.View!.Converting, "もうひらがなの文節なら、今までどおり変換をやめる");
    }

    [Fact]
    public static void Issue493_ShiftEnterCommitsUpToTheSelectedClause()
    {
        var k = new Keyboard { PartialCommit = true };
        k.Type("tanniwotoru ");
        k.Press(VirtualKeys.Left);
        Assert.Equal("単位を取る", string.Concat(k.Host.View!.Clauses!));
        k.Host.PhysicalShift = true;
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Return);
        k.Key(VirtualKeys.LShift, up: true);
        k.Host.PhysicalShift = false;
        Assert.Equal("単位を", k.Host.Document, "選んでいる文節までを確定");
        Assert.Equal("とる", k.Showing, "残りは未確定のまま");
        k.Type("\n");
        Assert.Equal("単位をとる", k.Host.Document);

        // 「英字を主に入力」でも、日本語に変換した文節の残りは Space で空白を足さず変換できる
        var converter = new SplitConverter(new()
        {
            ["たんいをとる"] = [new("たんいを", "単位を"), new("とる", "取る")],
            ["とる"] = [new("とる", "取る")],
        });
        var englishFirst = new Keyboard(converter: converter) { PartialCommit = true, EnglishFirstInput = true };
        englishFirst.Type("tanniwotoru");
        englishFirst.Press(VirtualKeys.Convert);
        englishFirst.Press(VirtualKeys.Left);
        englishFirst.TypeKeys((VirtualKeys.Return, true));
        Assert.Equal("単位を", englishFirst.Host.Document);
        Assert.Equal("とる", englishFirst.Showing);
        englishFirst.Press(VirtualKeys.Space);
        Assert.Equal("取る", englishFirst.Showing, "残りの読みを Space で変換できる");
        englishFirst.Press(VirtualKeys.Return);
        Assert.Equal("単位を取る", englishFirst.Host.Document);
    }

    [Fact]
    public static void Issue1016_PageKeysTurnCandidatePages()
    {
        // #1016: 変換中の PageDown / PageUp で候補の一覧のページを送る (アプリに通して確定しない)
        var many = Enumerable.Range(1, 20).Select(i => "候補" + i).ToArray();
        var k = new Keyboard(moreCandidates: reading => reading == "かわ" ? many : []);
        k.Type("kawa ");
        k.Press(VirtualKeys.PageDown);
        Assert.True(k.Host.View is { Converting: true }, "確定しない");
        var page2 = k.Host.View!.Clauses![0];
        Assert.Equal(k.Host.View.Candidates[9], page2, "次のページの最初の候補");
        k.Press(VirtualKeys.PageUp);
        Assert.Equal(k.Host.View!.Candidates[0], k.Host.View.Clauses![0], "前のページに戻る");
        k.Press(VirtualKeys.PageUp); // 最初のページの前は最後のページ
        Assert.Equal(k.Host.View!.Candidates[(k.Host.View.Candidates.Count - 1) / 9 * 9], k.Host.View.Clauses![0], "最後のページ");
        Assert.Equal("", k.Host.Document, "まだ確定しない");
    }

    [Fact]
    public static void Issue989_NumberKeysCommitConversion()
    {
        // #989: 設定を OFF にすると、変換中の上の段の数字は、今の候補で確定してから数字を入力する (zu Space 1 → 図1)
        var off = new Keyboard { NumberKeysSelectCandidates = false };
        off.Type("kyouha ");
        Assert.True(off.Host.View is { Converting: true }, "変換中");
        off.Type("10\n");
        Assert.Equal("今日は10", off.Host.Document);
        // 既定 (ON) は今までどおり番号で選ぶ (数字は入らない)
        var on = new Keyboard();
        on.Type("kyouha ");
        on.Type("1");
        Assert.True(!on.Host.Document.Contains('1'), "番号で選ぶ: " + on.Host.Document);
    }
}
