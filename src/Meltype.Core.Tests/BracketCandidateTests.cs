// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;
using Meltype.Conversion;
using Meltype.Conversion.Engines;
using Meltype.Input;
using Meltype.Learning;

namespace Meltype.Tests;

public static class BracketCandidateTests
{
    // 仕様の入力別一覧。片括弧も同じ側だけを同じ順序で出す。
    private static readonly (string Input, string Order)[] Cases =
    [
        ("「」", "「」 ｢｣ 『』 ［］ [] 【】 〔〕"),
        ("『』", "『』 「」 ［］ [] 【】 〔〕 ｢｣"),
        ("（）", "（） ()"),
        ("()", "() （）"),
        ("［］", "［］ [] 「」 『』 【】 〔〕 ｢｣"),
        ("[]", "[] ［］ 「」 『』 【】 〔〕 ｢｣"),
        ("｛｝", "｛｝ {}"),
        ("{}", "{} ｛｝"),
        ("【】", "【】 「」 『』 ［］ [] 〔〕 ｢｣"),
        ("〈〉", "〈〉 《》 ＜＞ <>"),
        ("《》", "《》 〈〉 ＜＞ <>"),
        ("〔〕", "〔〕 「」 『』 ［］ [] 【】 ｢｣"),
        ("｢｣", "｢｣ 「」 『』 ［］ [] 【】 〔〕"),
        ("＜＞", "＜＞ <> 〈〉 《》"),
        ("<>", "<> ＜＞ 〈〉 《》"),
    ];

    [Fact]
    public static void Brackets_AllShapesKeepTheirFamilyAndOrder()
    {
        foreach (var (input, order) in Cases)
        {
            foreach (var side in new[] { -1, 0, 1 })
            {
                var typed = side < 0 ? input : input[side].ToString();
                var expected = order.Split(' ').Select(p => side < 0 ? p : p[side].ToString());
                var actual = BracketCandidates.For(typed);
                Assert.True(actual is not null, typed);
                Assert.Equal(string.Join(" ", expected), string.Join(" ", actual!.Candidates), typed);
                Assert.Equal(typed, actual.Candidates[0]);
            }
        }
    }

    [Fact]
    public static void Brackets_WidthNotesFollowTheCandidateAfterReordering()
    {
        // 全候補の注記表は複製せず、幅の異なる入力で先頭が変わっても注記が追従することを確かめる。
        foreach (var (input, note) in new[] { ("「」", CandidateNote.FullWidth), ("｢｣", CandidateNote.HalfWidth) })
        {
            foreach (var side in new[] { -1, 0, 1 })
            {
                var typed = side < 0 ? input : input[side].ToString();
                var actual = BracketCandidates.For(typed)!;
                Assert.Equal(typed, actual.Candidates[0]);
                Assert.Equal(note, actual.Notes[0], "並べ替え後の先頭候補の幅");
                var unlabelled = side < 0 ? "『』" : "『』"[side].ToString();
                Assert.Equal(CandidateNote.None, actual.Notes[actual.Candidates.IndexOf(unlabelled)], "幅違いがない候補は注記なし");
            }
        }
    }

    [Fact]
    public static void Brackets_OnlySingleOrEmptyMatchedPairsAreSpecial()
    {
        foreach (var input in new[] { "", "「文」", "(abc)", "文「」", "「 」", " 「」", "「」 ", "「)", "［」", ")(", "「」()", "「『』」", "((", "\"", "”" })
            Assert.True(BracketCandidates.For(input) is null, input);
    }

    [Fact]
    public static void Brackets_EmptyQuotePairsOfferQuotePairs()
    {
        // 引用符は組 ("" '') だけを括弧と同じく組の候補にする (片方だけは開きと閉じが分からないので対象外)
        foreach (var (raw, candidates) in new[] { ("\"\"", "”” “” 〝〟 ＂＂ \"\""), ("''", "’’ ‘’ ＇＇ ''") })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(raw);
            k.Press(VirtualKeys.Space);
            Assert.Equal(candidates, string.Join(" ", k.Host.View!.Candidates), raw);
        }
    }

    [Fact]
    public static void Issue870_SpaceAndTabIncludeTheClosingBracket()
    {
        // `>` の単独 Space は Markdown の引用の確定 `> ` (#1301) のため対象外。
        foreach (var tab in new[] { false, true })
        {
            foreach (var square in new[] { false, true })
            {
                foreach (var raw in new[] { "[", "]", "[]", "(", ")", "()", "{", "}", "{}", "<", "<>" })
                {
                    var k = new TypingHarness.Keyboard(tabConversion: tab);
                    if (square) k.Symbols["[]"] = "［］";
                    k.Type(raw);
                    k.Press(tab ? VirtualKeys.Tab : VirtualKeys.Space);
                    var view = k.Host.View;
                    Assert.True(view?.Converting == true, $"{raw}, Tab={tab}, Square={square}");
                    var expected = raw.Replace("[", square ? "［" : "「").Replace("]", square ? "］" : "」");
                    Assert.Equal(expected, view!.Text, raw);
                    Assert.Equal(1, view.Clauses!.Count, raw);
                    Assert.Equal(0, view.SelectedIndex, raw);
                    Assert.Equal(string.Join(" ", BracketCandidates.For(expected)!.Candidates), string.Join(" ", view.Candidates), raw);
                }
            }
        }
    }

    [Fact]
    public static void Brackets_ZInputUsesDisplayedBrackets()
    {
        // Raw の z 記号入力ではなく、表示上の片括弧・ペアから専用候補を作る。
        foreach (var (raw, expected) in new[] { ("z[", "『"), ("z]", "』"), ("z[z]", "『』") })
        {
            var k = new TypingHarness.Keyboard { Symbols = { ["[]"] = "［］" } };
            k.Type(raw);
            k.Press(VirtualKeys.Space);
            var view = k.Host.View!;
            Assert.True(view.Converting, raw);
            Assert.Equal(expected, view.Text, raw);
            Assert.Equal(1, view.Clauses!.Count, raw);
            Assert.Equal(string.Join(" ", BracketCandidates.For(expected)!.Candidates), string.Join(" ", view.Candidates), raw);
        }
    }

    [Fact]
    public static void Brackets_FullWidthSettingAndKanaInputAreRespected()
    {
        var full = new TypingHarness.Keyboard { Symbols = { ["()"] = "（）" } };
        full.Type("() ");
        Assert.Equal("（） ()", string.Join(" ", full.Host.View!.Candidates));
        var kana = new TypingHarness.Keyboard { Kana = true };
        kana.TypeKeys((0xDB, true), (0xDD, true));
        kana.Press(VirtualKeys.Space);
        Assert.Equal("「」", kana.Host.View!.Text);
        Assert.Single(kana.Host.View.Clauses!);
    }

    [Fact]
    public static void Brackets_TabCyclesOnlyWithinItsFamily()
    {
        var k = new TypingHarness.Keyboard(tabConversion: true);
        k.Type("{}");
        k.Press(VirtualKeys.Tab);
        k.Press(VirtualKeys.Tab);
        Assert.Equal("｛｝", k.Host.View!.Text);
        k.Press(VirtualKeys.Tab);
        Assert.Equal("{}", k.Host.View!.Text);
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Tab);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.Equal("｛｝", k.Host.View!.Text);
        k.Press(VirtualKeys.Return);
        Assert.Equal("｛｝", k.Host.Document);
        var disabled = new TypingHarness.Keyboard();
        disabled.Type("{}");
        disabled.Press(VirtualKeys.Tab);
        Assert.True(disabled.Host.View?.Converting != true, "Tab変換無効なら変換を始めない");
    }

    [Fact]
    public static void Brackets_CannotResizeAndCancellationRestoresInput()
    {
        var k = new TypingHarness.Keyboard { Symbols = { ["[]"] = "［］" } };
        k.Type("[] ");
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Left);
        k.Press(VirtualKeys.Right);
        k.Key(VirtualKeys.LShift, up: true);
        Assert.Single(k.Host.View!.Clauses!);
        Assert.Equal("［］", k.Host.View.Text);
        k.SelectCandidate(2);
        Assert.Equal("「」", k.Host.View.Text);
        k.Press(VirtualKeys.Escape);
        Assert.True(!k.Host.View!.Converting, "Escで変換を取り消す");
        Assert.Equal("［］", k.Host.View.Text);
        Assert.Equal("", k.Host.Document);
    }

    [Fact]
    public static void Brackets_ContinueAfterConversionRestoresSelectionWithoutReordering()
    {
        foreach (var full in new[] { false, true })
        {
            // `>` の単独 Space は Markdown の引用の確定 `> ` (#1301) のため対象外。
            foreach (var raw in new[] { "[", "]", "[]", "(", ")", "()", "{", "}", "{}", "<", "<>" })
            {
                var k = new TypingHarness.Keyboard { ContinueAfterConversion = true };
                if (full) (k.Symbols["[]"], k.Symbols["()"]) = ("［］", "（）");
                k.Type(raw + " ");
                var candidates = k.Host.View!.Candidates.ToArray();
                var notes = k.Host.View.Notes!.ToArray();
                k.SelectCandidate(1);
                k.Type("a\b ");
                Assert.Equal(candidates[1], k.Host.View!.Text, raw);
                Assert.Equal(1, k.Host.View.SelectedIndex, raw);
                Assert.Equal(1, k.Host.View.Clauses!.Count, raw);
                Assert.Equal(string.Join(" ", candidates), string.Join(" ", k.Host.View.Candidates), raw);
                Assert.Equal(string.Join(" ", notes), string.Join(" ", k.Host.View.Notes!), raw);
                k.Press(VirtualKeys.Return);
                Assert.Equal(candidates[1], k.Host.Document, raw);

                // 選択の保持は同じ未確定入力の中だけ。次の入力の候補順・初期選択は変えない。
                k.Type(raw + " ");
                Assert.Equal(0, k.Host.View!.SelectedIndex, raw);
                Assert.Equal(string.Join(" ", candidates), string.Join(" ", k.Host.View.Candidates), raw);
                k.Press(VirtualKeys.Return);
            }
        }
    }

    [Fact]
    public static void Brackets_ContinuedTypingShowsTheReadingLikeOtherConversions()
    {
        // 続けて打つと表示は入力に戻り、選んだ形は再変換のときだけ復元する (ContinueAfterConversion の既存仕様)。
        var k = new TypingHarness.Keyboard { ContinueAfterConversion = true };
        k.Type("[] ");
        k.SelectCandidate(5);
        Assert.Equal("【】", k.Host.View!.Text);
        k.Type("a");
        Assert.Equal("", k.Host.Document, "続けて入力しても未確定");
        var shown = k.Host.View!.Text;
        Assert.True(!shown.Contains('【'), shown);
        k.Press(VirtualKeys.Return);
        Assert.Equal(shown, k.Host.Document);
    }

    [Fact]
    public static void Brackets_SessionContinuesTypingWithoutCommittingAndRestoresSelection()
    {
        var session = new TestSession(() => new Settings { ContinueAfterConversion = true, LiveConversion = true });
        session.HandleKey(0xDB, '[', false, false, false, false);
        session.HandleKey(0xDD, ']', false, false, false, false);
        var original = session.HandleKey(VirtualKeys.Space, null, false, false, false, false).View!;
        for (var i = 0; i < 4; i++) session.HandleKey(VirtualKeys.Space, null, false, false, false, false);
        var selected = session.HandleKey(VirtualKeys.Space, null, false, false, false, false);
        Assert.Equal("【】", selected.View!.Text);
        var continued = session.HandleKey('A', 'a', false, false, false, false);
        Assert.Empty(continued.Commits);
        Assert.True(!continued.View!.Text.Contains('【'), continued.View.Text);
        session.HandleKey(VirtualKeys.Back, null, false, false, false, false);
        var restored = session.HandleKey(VirtualKeys.Space, null, false, false, false, false).View!;
        Assert.Equal("【】", restored.Text);
        Assert.Equal(5, restored.SelectedIndex);
        Assert.Equal(string.Join(" ", original.Candidates), string.Join(" ", restored.Candidates));
        Assert.Equal("【】", session.CommitPending().Commits.Single().Text);
    }

    private sealed class CountingConverter : TestConverter
    {
        public int Calls { get; private set; }
        public override string? Convert(string reading, string? before) { Calls++; return reading; }
        public override IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? before)
        {
            Calls++;
            return [new(reading, reading)];
        }
    }

    [Fact]
    public static void Brackets_DoNotCallConvertersOrReadOrWriteLearning()
    {
        var history = new ConversionHistory(null);
        history.Remember("「", "【");
        history.Remember("」", "】");
        history.Remember("「」", "【】");
        var version = history.Version;
        var converter = new CountingConverter();
        var moreCalls = 0;
        foreach (var learning in new[] { false, true })
        {
            foreach (var raw in new[] { "[", "]", "[]", "()", "{}", "<>" })
            {
                var k = new TypingHarness.Keyboard(history: history, converter: converter,
                    moreCandidates: _ => { moreCalls++; return ["外部候補"]; })
                { Learning = learning };
                k.Type(raw + " ");
                Assert.Equal(0, k.Host.View!.SelectedIndex);
                k.SelectCandidate(1);
                k.Press(VirtualKeys.Return);
            }
        }
        Assert.Equal(version, history.Version, "選び直しても履歴を更新しない");
        Assert.Equal(0, converter.Calls, "括弧をエンジンに渡さない");
        Assert.Equal(0, moreCalls, "表示や候補送りでも外部候補を追加しない");
    }

    [Fact]
    public static void Brackets_TextAndMismatchesStillUseTheEngine()
    {
        foreach (var input in new[] { "[ka]", "(ka)", "[z[z]]" })
        {
            var converter = new CountingConverter();
            var k = new TypingHarness.Keyboard(converter: converter);
            k.Type(input + " ");
            Assert.True(converter.Calls > 0, input);
        }
        // 対にならない括弧だけの入力は、括弧の候補にせず打った記号のまま変換する (打った記号は変換エンジンに渡さない)
        foreach (var (input, shown) in new[] { ("[) ", "「)"), ("[][ ", "「」「") })
        {
            var mismatch = new TypingHarness.Keyboard();
            mismatch.Type(input);
            Assert.Equal(shown, mismatch.Host.View!.Text, input);
        }
        var direct = new TypingHarness.Keyboard(direct: true);
        direct.Type("[] ");
        Assert.True(direct.Host.View?.Converting != true, "直接入力を変換しない");
    }

    [Fact]
    public static void Brackets_SessionJsonAndClicksKeepNotesOutOfCommits()
    {
        var session = new TestSession(() => new Settings { TabConversion = true });
        session.HandleKey(0xDB, '[', false, false, false, false);
        session.HandleKey(0xDD, ']', false, false, false, false);
        var result = session.HandleKey(VirtualKeys.Tab, null, false, false, false, false);
        using var json = JsonDocument.Parse(result.ToJson());
        var view = json.RootElement.GetProperty("view");
        Assert.Equal(1, view.GetProperty("clauses").GetArrayLength());
        var list = view.GetProperty("candidates");
        Assert.Equal(7, list.GetProperty("items").GetArrayLength());
        Assert.Equal("全角", list.GetProperty("notes")[0].GetString());
        Assert.Equal("半角", list.GetProperty("notes")[1].GetString());
        Assert.Equal(JsonValueKind.Null, list.GetProperty("notes")[2].ValueKind);
        session.SelectCandidate(1);
        var committed = session.CommitPending();
        Assert.Equal("｢｣", string.Concat(committed.Commits.Select(c => c.Text)));
    }

    [Fact]
    public static void Brackets_CursorIntoBracketsCoversEveryPairCandidate()
    {
        foreach (var raw in new[] { "[]", "()", "{}", "<>", "\"\"", "''" })
        {
            var expected = BracketCandidates.For(raw switch { "[]" => "「」", "\"\"" => "””", "''" => "’’", _ => raw })!.Candidates;
            for (var i = 0; i < expected.Count; i++)
            {
                var k = new TypingHarness.Keyboard { CursorIntoBrackets = true };
                k.Type(raw + " ");
                k.SelectCandidate(i);
                k.Press(VirtualKeys.Return);
                Assert.Equal(expected[i], k.Host.Document);
                Assert.True(k.Host.Events.Contains("down:25"), expected[i]);
            }
        }
        foreach (var raw in new[] { "<>", "\"\"", "''" })
        {
            var unconverted = new TypingHarness.Keyboard { CursorIntoBrackets = true };
            unconverted.Type(raw + "\n");
            Assert.True(unconverted.Host.Events.Contains("down:25"), raw);
        }
        var single = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        single.Type("[ \n");
        Assert.True(!single.Host.Events.Contains("down:25"), "片括弧ではカーソルを戻さない");
    }

    [Fact]
    public static void Brackets_ClosingMatchesUnclosedOpenerInSameGroup()
    {
        var cases = new (string Preceding, string Typed, string ExpectedFirst, CandidateNote ExpectedNote)[]
        {
            ("【文", "」", "】", CandidateNote.None),
            ("『文", "」", "』", CandidateNote.None),
            ("［文", "」", "］", CandidateNote.FullWidth),
            ("[abc", "」", "]", CandidateNote.HalfWidth),
            ("〔文", "」", "〕", CandidateNote.None),
            ("｢文", "」", "｣", CandidateNote.HalfWidth),
            ("（文", ")", "）", CandidateNote.FullWidth),
            ("(abc", "）", ")", CandidateNote.HalfWidth),
            ("｛文", "}", "｝", CandidateNote.FullWidth),
            ("{abc", "｝", "}", CandidateNote.HalfWidth),
            ("《文", ">", "》", CandidateNote.None),
            ("〈文", ">", "〉", CandidateNote.None),
            ("＜文", ">", "＞", CandidateNote.FullWidth),
            ("<abc", "＞", ">", CandidateNote.HalfWidth),
        };
        foreach (var (preceding, typed, expectedFirst, expectedNote) in cases)
        {
            var actual = BracketCandidates.For(typed, preceding);
            Assert.True(actual is not null, $"{preceding} + {typed}");
            Assert.Equal(expectedFirst, actual!.Candidates[0], $"{preceding} + {typed}");
            Assert.Equal(expectedNote, actual.Notes[0], $"{preceding} + {typed}");
            Assert.Equal(string.Join(" ", BracketCandidates.For(expectedFirst)!.Candidates), string.Join(" ", actual.Candidates), $"{preceding} + {typed}");
        }
    }

    [Fact]
    public static void Brackets_ClosingTracksNestingLineBreakAndGroupBoundaries()
    {
        Assert.Equal("」", BracketCandidates.For("」", "【「文")!.Candidates[0]);
        Assert.Equal("】", BracketCandidates.For("」", "【「文」")!.Candidates[0]);
        Assert.Equal("」", BracketCandidates.For("」", "「文「文」")!.Candidates[0]);
        Assert.Equal("」", BracketCandidates.For("」", "【「文】")!.Candidates[0]);
        Assert.Equal("】", BracketCandidates.For("」", "【1) 文")!.Candidates[0]);
        Assert.Equal("）", BracketCandidates.For(")", "【（文")!.Candidates[0]);
        Assert.Equal("】", BracketCandidates.For("」", "【（文")!.Candidates[0]);
        Assert.Equal("」", BracketCandidates.For("」", "【文】")!.Candidates[0]);
        Assert.Equal("」", BracketCandidates.For("」", "【文】文")!.Candidates[0]);
        Assert.Equal("」", BracketCandidates.For("」", "【文\n文")!.Candidates[0]);
        Assert.Equal("」", BracketCandidates.For("」", "【文\r\n文")!.Candidates[0]);
        Assert.Equal("「", BracketCandidates.For("「", "【文")!.Candidates[0]);
        Assert.Equal("「」", BracketCandidates.For("「」", "【文")!.Candidates[0]);
    }

    [Fact]
    public static void Brackets_SpaceAndTabPreferMatchingClosingBracket()
    {
        foreach (var tab in new[] { false, true })
        {
            var k = new TypingHarness.Keyboard(tabConversion: tab);
            k.Type("[ ");
            k.SelectCandidate(5);
            k.Press(VirtualKeys.Return);
            k.Type("ka\n");
            k.Type("]");
            k.Press(tab ? VirtualKeys.Tab : VirtualKeys.Space);
            Assert.Equal("】", k.Host.View!.Text, $"Tab={tab}");
            Assert.Equal(0, k.Host.View.SelectedIndex, $"Tab={tab}");
            Assert.Equal("】", k.Host.View.Candidates[0], $"Tab={tab}");
            k.Press(VirtualKeys.Return);
            Assert.Equal("【か】", k.Host.Document, $"Tab={tab}");
            k.Type("]");
            k.Press(tab ? VirtualKeys.Tab : VirtualKeys.Space);
            Assert.Equal("」", k.Host.View!.Text, $"Tab={tab}");
            k.Press(VirtualKeys.Return);
        }
        var square = new TypingHarness.Keyboard { Symbols = { ["[]"] = "［］" } };
        square.Type("[ ");
        square.SelectCandidate(4);
        Assert.Equal("【", square.Host.View!.Text);
        square.Press(VirtualKeys.Return);
        square.Type("ka\n] ");
        Assert.Equal("】", square.Host.View!.Text);
        square.Press(VirtualKeys.Return);
        square.Type("] ");
        Assert.Equal("］", square.Host.View!.Text);
        square.Press(VirtualKeys.Return);
        var round = new TypingHarness.Keyboard();
        round.Type("( ");
        round.SelectCandidate(1);
        round.Press(VirtualKeys.Return);
        round.Type("ka\n) ");
        Assert.Equal("）", round.Host.View!.Text);
        round.Press(VirtualKeys.Return);
        Assert.Equal("（か）", round.Host.Document);
        var explicitClose = new TypingHarness.Keyboard();
        explicitClose.Type("[ ");
        explicitClose.SelectCandidate(5);
        explicitClose.Press(VirtualKeys.Return);
        explicitClose.Type("z] ");
        Assert.Equal("』", explicitClose.Host.View!.Text);
        explicitClose.Press(VirtualKeys.Escape);
        explicitClose.Press(VirtualKeys.Escape);
        explicitClose.Type("[ ");
        Assert.Equal("「", explicitClose.Host.View!.Text);
        explicitClose.Press(VirtualKeys.Escape);
        explicitClose.Press(VirtualKeys.Escape);
        explicitClose.Type("[] ");
        Assert.Equal("「」", explicitClose.Host.View!.Text);
    }

    [Fact]
    public static void Brackets_WrapSelectionOffersWrappedCandidatesOnSpaceAndReplacesOnCommit()
    {
        var history = new ConversionHistory(null);
        var k = new TypingHarness.Keyboard(history: history) { CursorIntoBrackets = true };
        k.Host.Selection = new ReconversionSelection("今日", "きょう");
        k.Type("[");
        // 開き記号を押した時点では変換を始めず、通常の入力のまま
        Assert.False(k.Host.View?.Converting == true);
        Assert.Equal("「", k.Showing);

        k.Type(" ");
        Assert.True(k.Host.View?.Converting == true, "開き記号だけの状態で Space を押すと囲み候補を開く");
        Assert.Equal("「今日」", k.Host.View!.Candidates[0]);
        Assert.Contains("『今日』", k.Host.View.Candidates);
        Assert.Contains("【今日】", k.Host.View.Candidates);
        Assert.Contains("[今日]", k.Host.View.Candidates);
        Assert.Contains("「", k.Host.View.Candidates);
        Assert.Empty(k.Host.Output);

        k.Press(VirtualKeys.Return);
        Assert.Contains("replace:今日:「今日」", k.Host.Events);
        Assert.Equal("「今日」", k.Host.Document);
        Assert.DoesNotContain("down:25", k.Host.Events);
        Assert.Null(history.Get("["));

        // 入力開始後にフロント側で選択範囲が消えても (TSF・macOS・IBus 等)、開始時の選択文字から囲み候補を出せる
        var cleared = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        cleared.Host.Selection = new ReconversionSelection("今日", "きょう");
        cleared.Type("[");
        cleared.Host.Selection = null;
        cleared.Type(" ");
        Assert.Equal("「今日」", cleared.Host.View!.Candidates[0]);

        // バッククォート・記号の形の設定 (Symbols) に応じた囲み
        var backtick = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        backtick.Host.Selection = new ReconversionSelection("api", "api");
        backtick.Type("` ");
        Assert.Equal(["`api`", "`"], backtick.Host.View!.Candidates);
        backtick.Press(VirtualKeys.Return);
        Assert.Equal("`api`", backtick.Host.Document);

        var square = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        square.Settings.Symbols["[]"] = "［］";
        square.Host.Selection = new ReconversionSelection("api", "api");
        square.Type("[ ");
        Assert.Equal("［api］", square.Host.View!.Candidates[0]);

        var fullRound = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        fullRound.Settings.Symbols["()"] = "（）";
        fullRound.Host.Selection = new ReconversionSelection("api", "api");
        fullRound.Type("( ");
        Assert.Equal("（api）", fullRound.Host.View!.Candidates[0]);
    }

    [Fact]
    public static void Brackets_WrapSelectionRespectsEscapeAndExclusions()
    {
        // Esc で変換を抜け、もう一度 Esc で取り消すと元の選択文字を置換せず残す
        var k = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        var selection = new ReconversionSelection("今日", "きょう");
        k.Host.Selection = selection;
        k.Type("[ ");
        Assert.Equal("「今日」", k.Showing);
        k.Press(VirtualKeys.Escape);
        Assert.Equal("「", k.Showing);
        k.Press(VirtualKeys.Escape);
        Assert.True(ReferenceEquals(selection, k.Host.Selection));
        Assert.DoesNotContain(k.Host.Events, e => e.StartsWith("replace:", StringComparison.Ordinal));
        Assert.False(k.Captured);

        // CursorIntoBrackets が OFF のときは Space でも囲み候補を出さない
        var off = new TypingHarness.Keyboard { CursorIntoBrackets = false };
        off.Host.Selection = new ReconversionSelection("今日", "きょう");
        off.Type("[ ");
        Assert.Equal("「", off.Host.View!.Candidates[0]);
        Assert.DoesNotContain("「今日」", off.Host.View.Candidates);

        // 複数行選択や 256 文字超の選択では囲み候補を出さない
        var multiline = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        multiline.Host.Selection = new ReconversionSelection("a\nb", "a\nb");
        multiline.Type("[ ");
        Assert.Equal("「", multiline.Host.View!.Candidates[0]);

        var tooLong = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        var longText = new string('あ', 257);
        tooLong.Host.Selection = new ReconversionSelection(longText, longText);
        tooLong.Type("[ ");
        Assert.Equal("「", tooLong.Host.View!.Candidates[0]);
    }

    [Fact]
    public static void Brackets_WrapSelectionOverwritesWhenTypingContinuesAfterOpener()
    {
        // foo を選択した状態で (bar)・(1)・[1]・( Tab x を打つと、いずれも main と同じく選択文字を上書きする
        var k = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        k.Host.Selection = new ReconversionSelection("foo", "foo");
        k.Type("(bar)\n");
        Assert.Contains("replace:foo:(bar)", k.Host.Events);
        Assert.Equal("(bar)", k.Host.Document);

        var numRound = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        numRound.Host.Selection = new ReconversionSelection("foo", "foo");
        numRound.Type("(1)\n");
        Assert.Contains("replace:foo:(1)", numRound.Host.Events);
        Assert.Equal("(1)", numRound.Host.Document);

        var numSquare = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        numSquare.Host.Selection = new ReconversionSelection("foo", "foo");
        numSquare.Type("[1]\n");
        Assert.Contains("replace:foo:「1」", numSquare.Host.Events);
        Assert.Equal("「1」", numSquare.Host.Document);

        var tab = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        tab.Host.Selection = new ReconversionSelection("foo", "foo");
        tab.Type("(\tx\n");
        Assert.Equal("(x", tab.Host.Document);

        // 日本語の入力を続けても同様に選択文字を上書きする
        var ja = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        ja.Host.Selection = new ReconversionSelection("foo", "foo");
        ja.Type("[aiu]\n");
        Assert.Contains("replace:foo:「あいう」", ja.Host.Events);
        Assert.Equal("「あいう」", ja.Host.Document);

        // 開き記号に続けて閉じ記号を打ったときは空の括弧で上書きし、中にカーソルを移す
        var empty = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        empty.Host.Selection = new ReconversionSelection("foo", "foo");
        empty.Type("()\n");
        Assert.Equal("()", empty.Host.Document);
        Assert.Contains("down:25", empty.Host.Events);

        // Space で囲み候補を開き、さらに Space で別候補を選んだあとに Enter で確定すると、その候補で選択文字を囲む
        var chosen = new TypingHarness.Keyboard { CursorIntoBrackets = true };
        chosen.Host.Selection = new ReconversionSelection("foo", "foo");
        chosen.Type("(  \n");
        Assert.Contains("replace:foo:（foo）", chosen.Host.Events);
        Assert.Equal("（foo）", chosen.Host.Document);
    }
}
