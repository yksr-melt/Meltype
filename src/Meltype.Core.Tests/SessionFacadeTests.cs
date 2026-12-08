// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using System.Text.Json;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;

namespace Meltype.Tests;

/// <summary>Mac 版・Linux 版のように、キーを 1 つずつ <see cref="Ime.ImeHost"/> に渡し、使ったかをその場で受け取るテスト。</summary>
public static class SessionFacadeTests
{
    private static TestSession Create() => new(() => new Settings { LiveConversion = false });

    /// <summary>文字を 1 つずつ打つ (英字は大文字なら Shift 付き)。</summary>
    internal static List<SessionResult> Type(TestSession session, string text, string? before = null)
    {
        var results = new List<SessionResult>();
        foreach (var c in text)
        {
            var (vk, ch, shift) = KeyOf(c);
            results.Add(session.HandleKey(vk, ch, shift, false, false, false, before));
        }
        return results;
    }

    /// <summary>
    /// フロントの代わりに、キーごとにキャレットの前の文字 (確定した文字とアプリに通した文字。変換中の文字は入れない) を渡して打つ。
    /// 確定は、確定し直し (deleteBefore) も含めてそのまま field に入れる。
    /// </summary>
    internal static List<SessionResult> Type(TestSession session, string text, Field field)
    {
        var results = new List<SessionResult>();
        foreach (var c in text)
        {
            var (vk, ch, shift) = KeyOf(c);
            var result = session.HandleKey(vk, ch, shift, false, false, false, field.Text);
            foreach (var edit in result.Commits) field.Text = field.Text[..^Math.Min(edit.DeleteBefore, field.Text.Length)] + edit.Text;
            if (!result.Consumed) field.Text = c == '\b' ? field.Text[..^Math.Min(1, field.Text.Length)] : field.Text + c;
            results.Add(result);
        }
        return results;
    }

    internal sealed class Field(string text = "")
    {
        public string Text { get; set; } = text;
    }

    private static (int Vk, char? Ch, bool Shift) KeyOf(char c)
    {
        var vk = c switch
        {
            ' ' => VirtualKeys.Space,
            '\n' => VirtualKeys.Return,
            '\b' => VirtualKeys.Back,
            ',' => VirtualKeys.OemComma,
            '.' => VirtualKeys.OemPeriod,
            '-' => VirtualKeys.OemMinus,
            '"' or '\'' => 0xDE,
            '#' => '3',
            '(' => '9',
            ')' => '0',
            '[' or '{' => 0xDB,
            ']' or '}' => 0xDD,
            '/' => VirtualKeys.Oem2,
            _ when char.IsAsciiLetter(c) => char.ToUpperInvariant(c),
            _ => c,
        };
        char? ch = c is ' ' or '\n' or '\b' ? null : c;
        return (vk, ch, char.IsAsciiLetterUpper(c) || c is '(' or ')' or '{' or '}');
    }

    [Fact]
    public static void Issue1581_BracketCommitConsumesEnter()
    {
        foreach (var enabled in new[] { false, true })
        {
            foreach (var live in new[] { false, true })
            {
                foreach (var control in new[] { false, true })
                {
                    foreach (var (raw, expected) in new[] { ("[]", "「」"), ("()", "()"), ("{}", "｛｝") })
                    {
                        var settings = new Settings { CursorIntoBrackets = enabled, LiveConversion = live };
                        var session = new TestSession(() => settings);
                        Type(session, raw);
                        var result = session.HandleKey(VirtualKeys.Return, null, false, control, false, false);
                        var context = $"{raw}, 設定={enabled}, ライブ変換={live}, Ctrl={control}: {result.ToJson()}";
                        Assert.True(result.Consumed, "確定に使った Enter をアプリへ渡さない: " + context);
                        Assert.Equal(expected, string.Concat(result.Commits.Select(c => c.Text)), context);
                        Assert.True(result.View is null, context);
                        Assert.Equal(enabled ? 1 : 0, result.Commits.Single().CaretBack, context);
                        using var json = JsonDocument.Parse(result.ToJson());
                        Assert.Equal(enabled ? 1 : 0, json.RootElement.GetProperty("commits")[0].GetProperty("moveCaretBack").GetInt32(), context);
                        Assert.True(!session.HandleKey(VirtualKeys.Return, null, false, control, false, false).Consumed,
                            "確定後にもう一度押した Enter はアプリで使える: " + context);
                    }
                }
            }
        }
    }

    [Fact]
    public static void Issue1581_CaretBackFollowsTheSelectedPair()
    {
        foreach (var raw in new[] { "[]", "()", "{}" })
        {
            var expected = BracketCandidates.For(raw == "[]" ? "「」" : raw)!.Candidates;
            for (var index = 0; index < expected.Count; index++)
            {
                var session = new TestSession(() => new Settings { CursorIntoBrackets = true });
                Type(session, raw + " ");
                session.SelectCandidate(index);
                var result = Type(session, "\n").Single();
                var edit = result.Commits.Single();
                Assert.True(result.Consumed, result.ToJson());
                Assert.Equal(expected[index], edit.Text);
                // 半角の ｢｣ は既存の BracketPairs の対象外。この修正では対象を広げない。
                Assert.Equal(expected[index] == "｢｣" ? 0 : 1, edit.CaretBack, edit.Text);
            }
        }
    }

    [Fact]
    public static void Issue1581_BracketCandidateCommitCanStartTheNextComposition()
    {
        foreach (var enabled in new[] { false, true })
        {
            var session = new TestSession(() => new Settings { CursorIntoBrackets = enabled });
            Type(session, "[] ");
            var result = Type(session, "k").Single();
            Assert.True(result.Consumed, result.ToJson());
            Assert.Equal("「」", result.Commits.Single().Text);
            Assert.Equal(enabled ? 1 : 0, result.Commits.Single().CaretBack);
            Assert.Equal("k", result.View!.Text);
        }
    }

    [Fact]
    public static void Issue1581_NonPairsDoNotRequestCaretMovement()
    {
        foreach (var raw in new[] { "[", "[a]", "abc" })
        {
            var session = new TestSession(() => new Settings { CursorIntoBrackets = true });
            Type(session, raw);
            var result = Type(session, "\n").Single();
            Assert.True(result.Consumed, result.ToJson());
            Assert.True(result.Commits.All(c => c.CaretBack == 0), result.ToJson());
        }
    }

    [Fact]
    public static void Issue1581_CommitPendingReturnsTheCaretRequestWithoutPassingAKey()
    {
        foreach (var full in new[] { false, true })
        {
            var session = new TestSession(() => new Settings { CursorIntoBrackets = true, Symbols = full ? new() { ["()"] = "（）" } : [] });
            Type(session, "()");
            var result = session.CommitPending();
            Assert.True(result.Consumed, result.ToJson());
            Assert.Equal(full ? "（）" : "()", result.Commits.Single().Text);
            Assert.Equal(1, result.Commits.Single().CaretBack);
            Assert.Equal(0, session.CommitPending().Commits.Count, "次の要求に移動を持ち越さない");
        }
    }

    [Fact]
    public static void MacMixedInputRegression()
    {
        foreach (var (input, expected) in new[] {
            ("wsldeshell", "wslでshell"),
            ("kyouhagoogledekensaku", "今日はgoogleで検索"),
            ("seeyouagain", "seeyouagain"),
            ("I want to go to the park", "I want to go to the park"),
            ("Zorgblax", "Zorgblax"),
            ("stackoverflow", "stackoverflow"),
            ("https://example.com", "https://example.com"),
            ("alice@example.com", "alice@example.com"),
            ("getUserName", "getUserName"),
            ("google  shell", "google  shell"),
            ("google\u3000shell", "google\u3000shell"),
            ("get_user_name", "get_user_name") })
        {
            var session = new TestSession(() => new Settings { LiveConversion = true }, detector: CompositionDetector.CreateDefault());
            var results = Type(session, input + "\n");
            var output = "";
            for (var i = 0; i < results.Count; i++)
            {
                foreach (var edit in results[i].Commits)
                    output = output[..Math.Max(0, output.Length - edit.DeleteBefore)] + edit.Text;
                if (!results[i].Consumed) output += (input + "\n")[i];
            }
            Assert.Equal(expected, output, input);
        }
    }

    /// <summary>長い URL の直後に打った英字を、URL の途中の / から始まる /command の名前とみなさない (#2199)。</summary>
    [Fact]
    public static void Issue2199_RomajiAfterLongUrlComposes()
    {
        foreach (var url in new[] { "https://github.com/yksr-melt/Meltype/issues/2199", "https://github.com/Meltype" })
        {
            var field = new Field(url);
            var results = Type(Create(), "kyouha\n", field);
            Assert.True(results.All(r => r.Consumed), $"{url} の後ろで打った英字はアプリに渡さない");
            Assert.Equal(url + "きょうは", field.Text);
        }
    }

    [Fact]
    public static void Romaji_ComposesAndEnterCommits()
    {
        var session = Create();
        var results = Type(session, "kyouha");
        Assert.True(results.All(r => r.Consumed), "打った英字はアプリに渡さない");
        Assert.Equal("きょうは", results[^1].View?.Text);
        var enter = Type(session, "\n")[0];
        Assert.True(enter.Consumed, "Enter は確定に使う");
        Assert.Equal("きょうは", enter.Commits.Single().Text);
        Assert.True(enter.View is null, "確定したら変換ボックスを閉じる");
    }

    [Fact]
    public static void MacOperationKeysCommitAndPassThroughWithoutInsertingFunctionCharacters()
    {
        foreach (var vk in new[] { 0x2E, 0x0C, 0x70, 0x71, 0x72, 0x73, 0x74, 0x7A, 0x7B, 0x7C, 0x7D, 0x7E, 0x7F, 0x80, 0x81, 0x82, 0x83 })
        {
            foreach (var converting in new[] { false, true })
            {
                var session = Create();
                Type(session, "a");
                if (converting) Type(session, " ");
                var result = session.HandleKey(vk, null, false, false, false, false);
                Assert.True(!result.Consumed, $"操作キー {vk:X} はアプリへ渡す");
                Assert.Equal("あ", result.Commits.Single().Text);
                Assert.True(result.View is null, "確定後に変換表示を閉じる");
                Assert.True(!session.HandleKey(vk, null, false, false, false, false).Consumed, "未確定なしでもアプリへ渡す");
            }
        }
    }

    [Fact]
    public static void CtrlEnterDuringCompositionCommitsWithoutSending()
    {
        // 変換中の Ctrl+Enter (送信のショートカット) は確定だけ行い、キーはアプリへ渡さない。
        // 渡すと、アプリが確定を反映する前に送信し、確定した文字が欠けた内容が送られる。
        var session = Create();
        Type(session, "tadokoro");
        var chord = session.HandleKey(VirtualKeys.Return, null, false, true, false, false);
        Assert.True(chord.Consumed, "変換中の Ctrl+Enter はアプリへ渡さない");
        Assert.Equal("たどころ", chord.Commits.Single().Text);
        Assert.True(chord.View is null, "確定したら変換ボックスを閉じる");

        // 変換が無い状態の Ctrl+Enter はアプリへ渡す (アプリが送信できる)。
        var again = session.HandleKey(VirtualKeys.Return, null, false, true, false, false);
        Assert.True(!again.Consumed, "確定後の Ctrl+Enter はアプリへ渡す");
        Assert.Equal(0, again.Commits.Count, "確定後の Ctrl+Enter は何も確定しない");
    }

    [Fact]
    public static void EnglishWord_SpaceCommitsWithSpace()
    {
        var session = Create();
        var results = Type(session, "google ");
        Assert.Equal("google ", results[^1].Commits.Single().Text);
    }

    [Fact]
    public static void TsfDirectMode_RomajiDetectionSwitchesToJapaneseWithoutReplayingLastKey()
    {
        var settings = new Settings { DirectModeAutoDetect = true };
        var session = new TestSession(() => settings,
            classifyDirect: (letters, _) => letters.Length >= 2 ? Detection.Verdict.Japanese : Detection.Verdict.Undecided)
        {
            Direct = true,
        };

        var results = Type(session, "ka", new Field());

        Assert.True(!results[0].Consumed, "判定中の1文字目は英数のまま入力欄へ渡す");
        Assert.True(results[1].Consumed, "日本語と判定したキーはローマ字として再送しない");
        Assert.Equal(1, results[1].Commits.Single().DeleteBefore, "入力欄にすでに届いた1文字目だけ消す");
        Assert.Equal("k", results[1].Commits.Single().Expect, "TSFが削除できるよう実際に届いた文字を照合する");
        Assert.Equal("か", results[1].View?.Text, "ローマ字を変換中のかなにする");
        Assert.True(!session.Direct, "英数状態を日本語入力に切り替える");
    }

    [Fact]
    public static void TsfDirectMode_RomajiDetectionCanBeDisabled()
    {
        var settings = new Settings { DirectModeAutoDetect = false };
        var session = new TestSession(() => settings, classifyDirect: (_, _) => Detection.Verdict.Japanese)
        {
            Direct = true,
        };

        var results = Type(session, "ka", new Field());

        Assert.True(results.All(result => !result.Consumed && result.View is null && result.Commits.Count == 0),
            "設定 OFF ならローマ字判定や文字の置換をしない");
        Assert.True(session.Direct, "英数状態を維持する");
    }

    [Fact]
    public static void TsfDirectMode_ManualJapaneseToggleResumesNormalComposition()
    {
        var settings = new Settings { DirectModeAutoDetect = true };
        long now = 0;
        var session = new TestSession(() => settings, classifyDirect: (_, _) => Detection.Verdict.Undecided, timeMs: () => now)
        {
            Direct = true,
        };

        Assert.True(!Type(session, "k")[0].Consumed, "英数状態で判定中のキーは入力欄へ渡す");

        session.Direct = false;
        now += 1000;
        var japanese = Type(session, "ai");

        Assert.True(japanese.All(result => result.Consumed), "手動で日本語に戻した後は通常のローマ字入力として扱う");
        Assert.Equal("あい", japanese[^1].View?.Text, "古い判定中の英字が後から英語判定されない");
    }

    [Fact]
    public static void TsfDirectMode_ResumesDetectionAfterUnsentEnglishWordBoundary()
    {
        var settings = new Settings { DirectModeAutoDetect = true };
        var session = new TestSession(() => settings,
            classifyDirect: (letters, _) => letters.Equals("ka", StringComparison.OrdinalIgnoreCase) ? Detection.Verdict.Japanese
                : letters.Length >= 3 ? Detection.Verdict.English
                : Detection.Verdict.Undecided)
        {
            Direct = true,
        };

        var english = Type(session, "hello");
        Assert.True(english.All(result => !result.Consumed && result.View is null && result.Commits.Count == 0),
            "英語と分かった語の続きはそのまま入力する");
        Assert.True(session.Direct, "英語の語では英数状態を維持する");

        // TSFは普通の空白をMeltypeに送らずアプリへ直接渡す。次のキーでキャレット前の空白を見て検知を再開する。
        var japanese = Type(session, "ka", "hello ");
        Assert.True(japanese[1].Consumed, "区切りの後の語は日本語判定され、アプリへ素通ししない");
        Assert.True(!session.Direct, "ローマ字の語は日本語入力に切り替える");
    }

    [Fact]
    public static void TsfDirectMode_StopsCheckingAfterIdleTimeout()
    {
        var settings = new Settings { DirectModeAutoDetect = true };
        long now = 0;
        var session = new TestSession(() => settings, classifyDirect: (_, _) => Detection.Verdict.Undecided, timeMs: () => now)
        {
            Direct = true,
        };

        var first = Type(session, "k")[0];
        now += 750;
        var second = Type(session, "a")[0];

        Assert.True(!first.Consumed && !second.Consumed, "無入力 0.7 秒後は英数のまま続ける");
        Assert.True(session.Direct, "英数状態を維持する");
    }

    [Fact]
    public static void TsfDirectMode_HyphenatedRomajiDeletesExactReplayedText()
    {
        var settings = new Settings { DirectModeAutoDetect = true };
        foreach (var (word, expectedDelete, expectedText) in new[] { ("ro-", 2, "ro"), ("e-ma", 3, "e-m") })
        {
            var session = new TestSession(() => settings,
                classifyDirect: (letters, _) => letters == "ma" ? Detection.Verdict.Japanese : Detection.Verdict.Undecided)
            {
                Direct = true,
            };

            var result = Type(session, word, new Field())[^1];

            Assert.True(result.Consumed, $"{word}: 日本語と判定したキーを再送しない");
            Assert.Equal(expectedDelete, result.Commits.Single().DeleteBefore, $"{word}: 入力済みの文字数だけ削除する");
            Assert.Equal(expectedText, result.Commits.Single().Expect, $"{word}: 入力欄の実際の文字列を照合する");
        }
    }

    [Fact]
    public static void TsfDirectMode_CaretMoveDropsHeldTextAndReplayHistory()
    {
        var settings = new Settings { DirectModeAutoDetect = true };
        var session = new TestSession(() => settings,
            classifyDirect: (letters, _) => letters == "wa" ? Detection.Verdict.Japanese : Detection.Verdict.Undecided)
        {
            Direct = true,
        };

        Type(session, "k", new Field());
        // キャレットが入力欄の先頭に移った
        session.CaretMoved(0);
        var result = Type(session, "wa", new Field())[^1];

        Assert.True(result.Consumed, "キャレット移動後のローマ字を日本語と判定する");
        Assert.Equal(1, result.Commits.Single().DeleteBefore, "移動前の文字を削除対象に含めない");
        Assert.Equal("w", result.Commits.Single().Expect, "移動前に判定中だった文字を照合対象に含めない");
    }

    [Fact]
    public static void TsfDirectMode_EmptyCaretAfterEnglishWordRestartsDetection()
    {
        var settings = new Settings { DirectModeAutoDetect = true };
        var session = new TestSession(() => settings,
            classifyDirect: (letters, _) => letters == "ka" ? Detection.Verdict.Japanese
                : letters.Length >= 3 ? Detection.Verdict.English
                : Detection.Verdict.Undecided)
        {
            Direct = true,
        };

        Type(session, "hello");
        Assert.True(session.DirectEnglishWord, "英語と判定した語を記録する");
        session.CaretMoved(0);
        var result = Type(session, "ka", before: "")[^1];

        Assert.True(result.Consumed, "空になった入力欄でも次の語をローマ字判定する");
        Assert.Equal("か", result.View?.Text, "日本語の変換中に切り替わる");
    }

    [Fact]
    public static void KeysOutsideComposition_GoToTheApp()
    {
        var session = Create();
        Assert.True(!session.HandleKey(VirtualKeys.Left, null, false, false, false, false).Consumed, "変換ボックスが空なら矢印はアプリへ");
        Assert.True(!session.HandleKey('C', 'c', false, false, false, true).Consumed, "Command + C はアプリの操作");
        Assert.True(!Type(session, " ")[0].Consumed, "空白はアプリへ");
        session.Direct = true;
        Assert.True(!Type(session, "a")[0].Consumed, "英数 (直接入力) ならすべてアプリへ");
    }

    [Fact]
    public static void NavigationKeysWithoutCharacters_CommitAndPassThrough()
    {
        foreach (var vk in new[] { 0x21, 0x22, 0x23, 0x24 }) // Page Up, Page Down, End, Home
        {
            var session = Create();
            Assert.True(!session.HandleKey(vk, null, false, false, false, false).Consumed, "未確定がなければアプリへ渡す");
            Type(session, "a");
            var result = session.HandleKey(vk, null, false, false, false, false);
            Assert.True(!result.Consumed, "未確定文字を確定してキーをアプリへ渡す");
            Assert.Equal("あ", result.Commits.Single().Text, "操作キーの特殊文字を含めない");
            Assert.True(result.View is null, "未確定表示を閉じる");
        }
    }

    [Fact]
    public static void AutoCorrect_ReplacesPreviousWord()
    {
        // i を確定したあと、want で英文と分かったら i を確定し直す (前の文字を消して入れ直す)
        var session = Create();
        var field = new Field();
        Type(session, "i ", field);
        var results = Type(session, "want ", field);
        Assert.True(results.SelectMany(r => r.Commits).Any(c => c.DeleteBefore > 0), "前の語を確定し直す");
    }

    [Fact]
    public static void AutoCorrect_TellsWhatToDelete()
    {
        // 確定し直すときは、消す文字 (前に確定した文字) も渡す。DLL は入力欄の文字が同じときだけ消す
        var session = Create();
        // i の確定 (Space で変換したものは、次の w で確定する) → want の確定のときに確定し直す
        var commits = Type(session, "i want ", new Field()).SelectMany(r => r.Commits).ToList();
        var index = commits.FindIndex(c => c.DeleteBefore > 0);
        Assert.True(index > 0, "前の語を確定し直す");
        var first = commits[0].Text;
        var correction = commits[index];
        Assert.Equal(first, correction.Expect);
        Assert.Equal(first.Length, correction.DeleteBefore);
        Assert.True(new SessionResult(true, [correction], null).ToJson().Contains($"\"removeBefore\":\"{first}\""), "JSON には消す文字を入れる");
        // 前の文字を消せないときに今の語だけを入れられるように、今の語も分けて渡す (Text をそのまま入れると I が二重に入る)
        Assert.Equal("I want ", correction.Text);
        Assert.Equal("want ", correction.Current);
        Assert.True(new SessionResult(true, [correction], null).ToJson().Contains("\"currentWord\":\"want \""), "JSON にも入れる");
    }

    [Fact]
    public static void Predictions_SentToNativeSide()
    {
        // Meltype IME の DLL も予測変換の候補の一覧を出せるように、候補と Tab で選んでいる候補を JSON に入れる
        var session = new TestSession(() => new Settings { PredictiveCandidates = true },
            services: new CompositionServices { Predictor = new Predictor(null, null, null) });
        // 固定の操作ガイドを出さない OS・入力方式 (Settings.ShowsGuide) では、文脈の案内だけ
        static string Guide(string hint) => new Settings().ShowsGuide ? hint : "";
        var typing = Type(session, "decis", "I made ")[^1];
        Assert.True(typing.View?.Predictions?.Contains("decision") == true, string.Join(",", typing.View?.Predictions ?? []));
        Assert.Equal("Tab 予測の候補を選ぶ", typing.View!.ContextHint, "予測の選択案内は固定の操作一覧と分けて返す");
        Assert.Equal("Tab 予測の候補を選ぶ" + Guide("　Space 変換　←→ 文節　Enter 確定　F7 カタカナ　F10 英字"), typing.View.Hint, "従来の予測の案内は変えない");
        Assert.True(typing.View.Suggestion is null, "予測の案内は書き間違いの修正ではない");
        Assert.True(typing.ToJson().Contains("\"candidates\":{\"items\":[\"") && typing.ToJson().Contains("\"selected\":-1,"), typing.ToJson());
        var tab = session.HandleKey(VirtualKeys.Tab, null, false, false, false, false, "I made ");
        Assert.True(tab.Consumed, "Tab は予測の候補を選ぶのに使う");
        Assert.Equal(0, tab.View?.SelectedPrediction);
        Assert.Equal(typing.View.Predictions![0], tab.View?.Text);
        Assert.Equal("Tab 予測の候補を選ぶ", tab.View?.ContextHint, "候補を選んでいる間も選択案内を残す");
        Assert.True(tab.ToJson().Contains("\"selected\":0,"), tab.ToJson());
        var back = session.HandleKey(VirtualKeys.Tab, null, true, false, false, false, "I made ");
        Assert.Equal(-1, back.View?.SelectedPrediction, "Shift+Tab で前に戻る (最初の前は選ばない状態)");
        var kana = session.HandleKey(VirtualKeys.F6, null, false, false, false, false).View!;
        Assert.True(kana.ContextHint is null, "予測を出さない表示では固定の操作一覧だけに戻る");
        Assert.Equal(Guide("Space/Tab 変換　←→ 文節　Enter 確定　F7 カタカナ　F10 英字"), kana.Hint);
        var converting = session.HandleKey(VirtualKeys.Space, null, false, false, false, false).View!;
        Assert.True(converting.Converting && converting.ContextHint is null, "変換中の固定の操作一覧は文脈の案内に含めない");
        Assert.Equal(Guide("←→ 文節　Space/↓ 候補　1〜9 選択　Shift+←→ 区切り　Enter 確定　Esc 戻る"), converting.Hint);
    }

    [Fact]
    public static void SelectPrediction_Commits()
    {
        // Meltype IME の候補の一覧で予測変換の候補をクリックしたら、その候補を確定する
        var session = new TestSession(() => new Settings { PredictiveCandidates = true },
            services: new CompositionServices { Predictor = new Predictor(null, null, null) });
        var predictions = Type(session, "decis", "I made ")[^1].View!.Predictions!;
        var result = session.SelectCandidate(1);
        Assert.Equal(predictions[1], result.Commits.Single().Text);
        Assert.True(result.View is null, "確定したら一覧を閉じる");
        Assert.True(session.SelectCandidate(0).Commits.Count == 0, "打っていないときは何もしない");
    }

    [Fact]
    public static void Commits_WithoutDeleteHaveNoExpect()
    {
        var session = Create();
        var commit = Type(session, "kyouha\n")[^1].Commits.Single();
        Assert.True(commit.Expect is null && commit.Current is null, "消さない確定には付けない");
        Assert.True(new SessionResult(true, [commit], null).ToJson().Contains("\"removeBefore\":null,\"currentWord\":null"), "JSON でも null");
    }

    [Fact]
    public static void AutoCorrect_NotAfterKeyPassedToApp()
    {
        // 確定したあと、アプリに渡したキー (矢印など) でキャレットが動いたかもしれない: 消す位置がずれるので確定し直さない
        // Enter で確定したあとも、次の語で確定し直す (動かさなければ)。英語で確定した sushi を、続けて打った がすき で日本語に直す
        var control = Create();
        var controlField = new Field("I love ");
        Type(control, "sushi\n", controlField);
        Assert.True(Type(control, "gasuki\n", controlField).SelectMany(r => r.Commits).Any(c => c.DeleteBefore > 0), "動かさなければ確定し直す");

        var session = Create();
        var field = new Field("I love ");
        Type(session, "sushi\n", field);
        var left = session.HandleKey(VirtualKeys.Left, null, false, false, false, false, field.Text);
        Assert.True(!left.Consumed, "変換していないときの矢印はアプリに渡す");
        var results = Type(session, "gasuki\n", field);
        Assert.True(!results.SelectMany(r => r.Commits).Any(c => c.DeleteBefore > 0), "関係ない文字を消さない");
    }

    [Fact]
    public static void AutoCorrect_NotAfterCaretMovedOutside()
    {
        // OS の IME がアプリに通したキー・クリックで動いたと知らせてきた (Meltype IME の "moved")
        // 英語で確定した sushi を、続けて打った がすき で日本語に直す入力で比べる (知らせが無ければ確定し直す)
        var control = Create();
        var controlField = new Field("I love ");
        Type(control, "sushi\n", controlField);
        Assert.True(Type(control, "gasuki\n", controlField).SelectMany(r => r.Commits).Any(c => c.DeleteBefore > 0), "知らせが無ければ確定し直す");

        var session = Create();
        var field = new Field("I love ");
        Type(session, "sushi\n", field);
        session.CaretMoved(0);
        var results = Type(session, "gasuki\n", field);
        Assert.True(!results.SelectMany(r => r.Commits).Any(c => c.DeleteBefore > 0), "関係ない文字を消さない");
    }

    [Fact]
    public static void ShortcutWhileComposing_CommitsThenPassesTheKey()
    {
        var session = Create();
        Type(session, "abc");
        var result = session.HandleKey('S', 's', false, false, false, true);
        Assert.True(!result.Consumed, "Command + S はアプリへ");
        Assert.True(result.Commits.Count == 1, "その前に変換ボックスの内容を確定する");
    }

    [Fact]
    public static void CtrlHWhileComposing_IsBackSpace()
    {
        // #150: Meltype IME・Mac・Linux も、入力中の Ctrl+H は確定せずに 1 音消す
        var session = Create();
        Type(session, "aiueo");
        var result = session.HandleKey('H', '\b', false, true, false, false);
        Assert.True(result.Consumed && result.Commits.Count == 0, "確定しない");
        Assert.Equal("あいうえ", result.View?.Text);
    }

    [Fact]
    public static void CtrlUiopWhileComposing_SwitchesKanaAndLetters()
    {
        // #60: Meltype IME・Mac・Linux も、入力中の Ctrl+U/I/O/P は確定せずに F6/F7/F10/F9 と同じ切り替えをする
        var session = Create();
        Type(session, "aiueo");
        foreach (var (key, expected) in new[] { ('P', "ａｉｕｅｏ"), ('O', "aiueo"), ('I', "アイウエオ"), ('U', "あいうえお") })
        {
            var result = session.HandleKey(key, null, false, true, false, false);
            Assert.True(result.Consumed && result.Commits.Count == 0, $"Ctrl+{key} で確定しない");
            Assert.Equal(expected, result.View?.Text, $"Ctrl+{key}");
        }
    }

    [Fact]
    public static void ShiftSpace_WhenEmpty_InsertsFullWidthSpace()
    {
        // #246: Meltype IME も、何も打っていないときの Shift+Space は全角スペース (英数のときは半角のままアプリへ)
        var session = Create();
        var result = session.HandleKey(VirtualKeys.Space, ' ', true, false, false, false, "");
        Assert.True(result.Consumed, "Shift+Space を受け取る");
        Assert.Equal("　", string.Concat(result.Commits.Select(c => c.Text)));

        session.Direct = true;
        result = session.HandleKey(VirtualKeys.Space, ' ', true, false, false, false, "");
        Assert.True(!result.Consumed && result.Commits.Count == 0, "英数ではアプリに通す");
    }

    [Fact]
    public static void FullWidthSpaceSetting_SpaceIsFullWidthAndShiftSpaceIsHalfWidth()
    {
        // #881: 設定「スペースの幅」が全角では、Meltype IME も何も打っていないときの Space が全角・Shift+Space が半角 (Meltype キーボードと同じ: #259)
        var settings = new Settings { SpaceWidth = SpaceWidth.FullWidth };
        var session = new TestSession(() => settings);
        var result = session.HandleKey(VirtualKeys.Space, ' ', false, false, false, false, "");
        Assert.True(result.Consumed, "Space を受け取る");
        Assert.Equal("　", string.Concat(result.Commits.Select(c => c.Text)));

        result = session.HandleKey(VirtualKeys.Space, ' ', true, false, false, false, "");
        Assert.True(result.Consumed, "Shift+Space を受け取る");
        Assert.Equal(" ", string.Concat(result.Commits.Select(c => c.Text)));

        session.Direct = true;
        result = session.HandleKey(VirtualKeys.Space, ' ', false, false, false, false, "");
        Assert.True(!result.Consumed && result.Commits.Count == 0, "英数ではアプリに通す");

        // 全角でなければ、Space はアプリに通す (DLL も受け取らない)
        settings.SpaceWidth = SpaceWidth.Standard;
        session = new TestSession(() => settings);
        result = session.HandleKey(VirtualKeys.Space, ' ', false, false, false, false, "");
        Assert.True(!result.Consumed && result.Commits.Count == 0, "全角でなければ通す");
    }

    [Fact]
    public static void RoleKeys_OnlyWhenSettingIsOnAndComposing()
    {
        // #199: 入力中の 変換・無変換・ひらがな/カタカナ は、設定が ON なら変換ボックスで使う。
        // 設定が OFF か、何も打っていなければ、今までどおり英数 / 日本語の切り替えに使う
        var settings = new Settings();
        var session = new TestSession(() => settings);
        Type(session, "kana");
        var off = session.HandleKey(VirtualKeys.NonConvert, null, false, false, false, false);
        Assert.True(off.Commits.Single().Text == "かな" && session.Direct, "設定が OFF なら確定して英数にする");
        settings.SeparateKeyRoles = true;
        session = new TestSession(() => settings);
        session.HandleKey(VirtualKeys.NonConvert, null, false, false, false, false);
        Assert.True(session.Direct, "何も打っていなければ英数にする");
        session.Direct = false;
        Type(session, "kana");
        var result = session.HandleKey(VirtualKeys.NonConvert, null, false, false, false, false);
        Assert.True(result is { Consumed: true } && result.Commits.Count == 0, "変換ボックスで処理する");
        Assert.Equal("kana", result.View?.Text);
        session.HandleKey(VirtualKeys.Kana, null, false, false, false, false);
        Assert.Equal("カナ", session.HandleKey(VirtualKeys.Kana, null, false, false, false, false).View?.Text);
    }

    [Fact]
    public static void ArrowWhileComposing_SelectsClauses()
    {
        var session = Create();
        Type(session, "kyouha");
        var result = session.HandleKey(VirtualKeys.Right, null, false, false, false, false);
        Assert.True(result.Consumed && result.View is { Converting: true }, "変換前の矢印は文節の選択に使う");
    }

    [Fact]
    public static void Candidates_CanBeSelectedByIndex()
    {
        var session = Create();
        Type(session, "sushi ");
        var view = session.SelectCandidate(2).View!;
        Assert.Equal(2, view.SelectedIndex);
        var commit = Type(session, "\n")[0];
        Assert.Equal(view.Candidates[2], commit.Commits.Single().Text);
    }

    [Fact]
    public static void Json_IsEscaped()
    {
        var result = new SessionResult(true, [new TextEdit(2, "a\"b\\c\n", "\"\\")], new CompositionView("x", [], -1, true, "h", ["x"], 0));
        const string expected = """{"consumed":true,"commits":[{"text":"a\"b\\c\n","removeBefore":"\"\\","currentWord":null,"moveCaretBack":0,"insertByPaste":false}],"view":{"text":"x","converting":true,"clauses":["x"],"selectedClause":0,"caretBack":0,"hint":"h","spellingSuggestion":null,"typedKeys":null,"candidates":null}}""";
        Assert.Equal(expected, result.ToJson());
    }

    [Fact]
    public static void ShowGuide_IsDecidedInTheViewForEveryFront()
    {
        // 固定の操作ガイドを出すかは本体が表示に入れて渡す (JSON のフロントも、変換ボックスを自分で描く Meltype キーボードも同じものを受け取る)
        foreach (var showGuide in new[] { true, false })
        {
            var settings = new Settings { ShowGuide = showGuide };
            var guide = settings.ShowsGuide;
            var session = new TestSession(() => settings, services: new CompositionServices { Predictor = new Predictor(null, null, null) });
            var typing = Type(session, "decis", "I made ")[^1];
            Assert.Equal(guide ? "Tab 予測の候補を選ぶ　Space 変換　←→ 文節　Enter 確定　F7 カタカナ　F10 英字" : "Tab 予測の候補を選ぶ", typing.View!.Hint,
                "ガイドを出さない設定では文脈の案内だけ");
            using var json = JsonDocument.Parse(typing.ToJson());
            Assert.Equal(typing.View.Hint, json.RootElement.GetProperty("view").GetProperty("hint").GetString(), "JSON は表示のまま");
            Assert.True(typing.View.Predictions!.Contains("decision"), "表示設定によらず予測候補を残す");
            session.HandleKey(VirtualKeys.F6, null, false, false, false, false);
            var converting = session.HandleKey(VirtualKeys.Space, null, false, false, false, false);
            Assert.True(converting.View is { Converting: true, ContextHint: null } view && (guide ? view.Hint.Length > 0 : view.Hint == ""), "変換中も表示設定を反映する");
        }
    }

    [Fact]
    public static void Json_Hint_IsEscaped()
    {
        const string hint = "Tab → \"google\"\\候補\n\r\t\u0001";
        const string suggestion = "もしかして: ブレスレット　<Tab>で修正";
        var view = new CompositionView("x", [], -1, false, hint, Suggestion: suggestion);
        using var json = JsonDocument.Parse(new SessionResult(true, [], view).ToJson());
        var result = json.RootElement.GetProperty("view");
        Assert.Equal(hint, result.GetProperty("hint").GetString(), "引用符・バックスラッシュ・制御文字をエスケープする");
        Assert.Equal(suggestion, result.GetProperty("spellingSuggestion").GetString(), "書き間違いの修正は独立して残す");
    }

    [Fact]
    public static void Json_HasTypedKeys_WhenSettingIsOn()
    {
        var session = new TestSession(() => new Settings { TypedKeys = TypedKeysStyle.Keys });
        var json = Type(session, "kyou")[^1].ToJson();
        Assert.True(json.Contains("\"typedKeys\":\"kyou\""), json);
    }

    [Fact]
    public static void CodeInput_PassesCodeButComposesCommentsAndStrings()
    {
        var session = Create();
        session.CodeInput = true;
        Assert.True(Type(session, "kyouha", "const value = ").All(r => !r.Consumed), "コードは英数のまま");
        Assert.True(Type(session, "hello").All(r => !r.Consumed), "周辺文字列が取得できない場合も英数");
        Assert.Equal("きょうは", Type(session, "kyouha", "// ")[^1].View?.Text);
        Type(session, "\n");
        Assert.Equal("きょうは", Type(session, "kyouha", "const text = \"")[^1].View?.Text);
        Type(session, "\n");
        Assert.Equal("きょうは", Type(session, "kyouha", "/* comment\n")[^1].View?.Text);
    }

    [Fact]
    public static void CodeInput_SetCodeLineMakesCodeJapaneseUntilCaretMoves()
    {
        var session = Create();
        session.CodeInput = true;
        const string line = "int x = 1;\nfoo(";
        // 入力欄の本体は、最初のキーで作る
        Type(session, "\n", line);
        Assert.True(session.CodeEnglishAt(line), "コードの行は英数");
        session.Toggle(line);
        Assert.True(!session.CodeEnglishAt(line), "コードの行を日本語にする");
        Assert.Equal("きょうは", Type(session, "kyouha", line)[^1].View?.Text);
        Type(session, "\n");
        session.CaretMoved(VirtualKeys.Return, false);
        Assert.True(!session.CodeEnglishAt(line + "今日は\n"), "改行しても日本語のまま");
        Assert.Equal("きょうは", Type(session, "kyouha", line + "今日は\n")[^1].View?.Text);
        Type(session, "\n");
        session.CaretMoved('A', false);
        Assert.True(!session.CodeEnglishAt("foo(a"), "英字を打っただけなら日本語のまま");
        session.CaretMoved(0x26, false);
        Assert.True(session.CodeEnglishAt(line), "矢印で別の場所に移ったら英数に戻す");
        Assert.True(Type(session, "hello", line).All(r => !r.Consumed), "英数に戻した");

        session.Toggle(line);
        session.CaretMoved(0, false);
        Assert.True(session.CodeEnglishAt(line), "クリックで英数に戻す");
        session.Toggle(line);
        session.CaretMoved('V', true);
        Assert.True(session.CodeEnglishAt(line), "Ctrl の操作で英数に戻す");
        session.Toggle(line);
        session.Toggle(line);
        Assert.True(session.CodeEnglishAt(line) && !session.Direct, "半角/全角 で英数に戻す (IME は開いたまま)");

        session.CodeTerminal = true;
        session.Toggle("$ ");
        session.CaretMoved(0, false);
        Assert.True(!session.CodeEnglishAt("$ "), "ターミナルは出力でキャレットが動いても日本語のまま");
        session.CaretMoved(0x26, false);
        Assert.True(session.CodeEnglishAt("$ "), "矢印で英数に戻す");
        session.Toggle("$ ");
        session.CodeTerminal = false;
        Assert.True(session.CodeEnglishAt(line), "エディターとターミナルを行き来したら英数に戻す");

        Assert.True(!session.CodeEnglishAt("// "), "コメントの中は日本語");
        session.CodeInput = false;
        Assert.True(!session.CodeEnglishAt(line), "コードの入力欄でなければ日本語");
    }

    [Fact]
    public static void Terminal_GeneralProfileAllowsJapaneseInput()
    {
        var settings = new Settings
        {
            LiveConversion = false,
            AppRules =
            [
                new AppRule
                {
                    Process = "foot",
                    Enabled = true,
                    Profile = AppProfile.General
                }
            ]
        };

        var session = new TestSession(() => settings)
        {
            AppName = "foot",
            CodeTerminal = true
        };

        Assert.Equal("いま", Type(session, "ima")[^1].View?.Text);
    }

    [Fact]
    public static void Terminal_CodeProfileKeepsCodeInput()
    {
        var settings = new Settings
        {
            LiveConversion = false,
            AppRules =
            [
                new AppRule
                {
                    Process = "foot",
                    Enabled = true,
                    Profile = AppProfile.Code
                }
            ]
        };

        var session = new TestSession(() => settings)
        {
            AppName = "foot",
            CodeTerminal = true
        };

        Assert.True(
            Type(session, "ima").All(r => !r.Consumed && r.View is null),
            "コードモードでは英字をそのまま通す"
        );
    }

    [Fact]
    public static void Terminal_WithoutProfileKeepsCodeInput()
    {
        var settings = new Settings
        {
            LiveConversion = false,
            AppRules = []
        };

        var session = new TestSession(() => settings)
        {
            AppName = "foot",
            CodeTerminal = true
        };

        Assert.True(
            Type(session, "ima").All(r => !r.Consumed && r.View is null),
            "設定がないターミナルでは英字をそのまま通す"
        );
    }

    [Fact]
    public static void Terminal_DisabledAppDoesNotAcceptInput()
    {
        var settings = new Settings
        {
            LiveConversion = false,
            AppRules =
            [
                new AppRule
                {
                    Process = "foot",
                    Enabled = false,
                    Profile = AppProfile.General
                }
            ]
        };

        var session = new TestSession(() => settings)
        {
            AppName = "foot",
            CodeTerminal = true
        };

        Assert.True(
            Type(session, "ima").All(r => !r.Consumed && r.View is null),
            "無効化されたアプリでは入力を受け持たない"
        );
    }

    [Fact]
    public static void CodeInput_ClosingQuoteStaysAscii()
    {
        var session = Create();
        session.CodeInput = true;
        var empty = Type(session, "\"", "x = \"")[0];
        Assert.True(!empty.Consumed && empty.Commits.Count == 0, "空の文字列を閉じる引用符は英数のまま通す");
        Assert.Equal("きょうは", Type(session, "kyouha", "x = \"")[^1].View?.Text);
        var close = Type(session, "\"", "x = \"")[0];
        Assert.True(!close.Consumed && close.Commits.Single().Text == "きょうは", "閉じる引用符は英数のまま通し、日本語は確定");
        Assert.True(session.CodeEnglishAt("x = \"今日は\""), "閉じたあとは英数");
        Assert.True(Type(session, "abc", "x = \"今日は\"").All(r => !r.Consumed), "閉じたあとのキーは英数のまま通す");
    }

    [Fact]
    public static void MixedInput_ConvertsJapaneseAndKeepsEnglish()
    {
        var session = Create();
        Type(session, "kyouhagoogledekensaku ");
        var result = Type(session, "\n")[0];
        Assert.Equal("今日はgoogleで検索", result.Commits.Single().Text);
    }

    [Fact]
    public static void CodeInput_FollowsTerminalQuotesFromTheTextBeforeCaret()
    {
        var session = Create();
        session.CodeInput = true;
        var field = new Field();
        Assert.True(Type(session, "echo \"", field).All(r => !r.Consumed), "シェルのコマンドは直接入力");
        Assert.Equal("きょうは", Type(session, "kyouha", field)[^1].View?.Text);
        var close = Type(session, "\"", field)[0];
        Assert.True(!close.Consumed && close.Commits.Single().Text == "きょうは", "閉じ引用符は英数のまま通し、日本語は確定");
        Assert.True(Type(session, "hello", field).All(r => !r.Consumed), "文字列の外では英数に戻す");
        Assert.True(Type(session, " \"\bkyouha", field).All(r => !r.Consumed), "打った引用符を消したらコード");
        Type(session, " # ", field);
        Assert.Equal("きょうは", Type(session, "kyouha", field)[^1].View?.Text);
    }

    [Fact]
    public static void CodeInput_ReactivationClearsExplicitJapanese()
    {
        // 同じ入力欄の再有効化 (Mac など): 明示的な日本語指定を引き継がない
        var session = Create();
        session.CodeInput = true;
        session.Toggle("echo ");
        Assert.True(!session.CodeEnglishAt("echo "), "明示的な日本語指定を有効にする");
        session.Send(new Ime.ImeEvent.CaretMoved(new Ime.ImeCaret { Moved = true, PassedKey = 0, FocusEntered = true }));
        Assert.True(session.CodeEnglishAt("echo "), "再有効化で明示的な日本語指定を初期化する");
        Assert.True(!Type(session, "k", "echo ").Single().Consumed, "コードの行に戻る");
    }

    [Fact]
    public static void CodeInput_CommentSlashesWithSigilWordsEnabled()
    {
        var session = Create();
        session.CodeInput = true;
        var field = new Field();
        Assert.True(Type(session, "// ", field).All(r => !r.Consumed), "コメントの開始は直接入力");
        Assert.Equal("きょうは", Type(session, "kyouha", field)[^1].View?.Text);
    }

    [Fact]
    public static void CodeInput_LineCommentsContinueAfterCommit()
    {
        // #1623: 本文前の空白や F7 の有無によらず、確定に使った Enter のあとも同じ行のコメントを書ける。
        foreach (var prefix in new[] { "", " ", "\t", "kome", "kome " })
            foreach (var marker in new[] { "//", "// ", "#", "# " })
                foreach (var sigils in new[] { false, true })
                    foreach (var katakana in new[] { false, true })
                    {
                        var session = new TestSession(() => new Settings { LiveConversion = false, SigilWordsDirect = sigils }) { CodeInput = true };
                        // 字下げはアプリの文字として渡す。Tab キーの補完操作とは区別する。
                        var field = new Field(prefix is " " or "\t" ? prefix : "");
                        if (prefix is not (" " or "\t")) Type(session, prefix, field);
                        Assert.True(Type(session, marker, field).All(r => !r.Consumed), prefix + marker);
                        Assert.Equal("こめんと", Type(session, "komento", field)[^1].View?.Text, prefix + marker);
                        if (katakana)
                            Assert.Equal("コメント", session.HandleKey(VirtualKeys.F7, null, false, false, false, false, field.Text).View?.Text);
                        var commit = Type(session, "\n", field).Single();
                        Assert.True(commit.Consumed && commit.View is null, "確定の Enter は改行しない: " + prefix + marker);
                        Assert.Equal(prefix + marker + (katakana ? "コメント" : "こめんと"), field.Text);
                        var next = Type(session, "a", field).Single();
                        Assert.True(next.Consumed, "コメント本文の続きは直接入力しない: " + field.Text);
                        Assert.Equal("あ", next.View?.Text, field.Text);
                    }
    }

    [Fact]
    public static void CodeInput_CommentSettingsControlEachMarker()
    {
        (Action<Settings, bool> Set, string[] Prefixes)[] comments =
        [
            ((s, on) => s.CodeCommentSlash = on, ["// ", "kome // "]),
            ((s, on) => s.CodeCommentHash = on, ["# ", "kome # "]),
            ((s, on) => s.CodeCommentDash = on, ["-- ", "kome -- "]),
            ((s, on) => s.CodeCommentBlock = on, ["/* ", "/* a\n ", "/* a\r\n * ", " * "]),
            ((s, on) => s.CodeCommentHtml = on, ["<!-- ", "<!--\n "]),
            ((s, on) => s.CodeCommentRem = on, ["REM ", "  rem "]),
        ];
        foreach (var terminal in new[] { false, true })
            foreach (var enabled in new[] { false, true })
                foreach (var (set, prefixes) in comments)
                    foreach (var prefix in prefixes)
                    {
                        var settings = new Settings { LiveConversion = false };
                        set(settings, enabled);
                        var session = new TestSession(() => settings) { CodeInput = true, CodeTerminal = terminal };
                        session.HandleKey(VirtualKeys.Shift, null, true, false, false, false, prefix);
                        Assert.Equal(!enabled, session.CodeEnglishAt(prefix), $"{prefix}, ON: {enabled}, terminal: {terminal}");
                        var field = new Field(prefix);
                        var results = Type(session, "ima", field);
                        if (enabled) Assert.Equal("いま", results[^1].View?.Text, prefix);
                        else
                        {
                            Assert.True(results.All(r => !r.Consumed && r.View is null && r.Commits.Count == 0), prefix);
                            Assert.Equal(prefix + "ima", field.Text, prefix);
                        }
                    }

        // ほかを OFF にしても、選んだ記号だけでコメントを書ける。
        foreach (var (set, prefixes) in comments)
        {
            var settings = WithoutCodeComments();
            set(settings, true);
            var session = new TestSession(() => settings) { CodeInput = true };
            Assert.Equal("いま", Type(session, "ima", new Field(prefixes[0]))[^1].View?.Text, prefixes[0]);
        }
    }

    [Fact]
    public static void CodeInput_DisabledDashCommentsPassCommandArguments()
    {
        // 引数の区切りの -- と、その後ろのファイル名・オプションを、Enter まで直接入力する。
        foreach (var command in new[] { "git checkout -- src/main.c", "npm run build -- --watch" })
        {
            var settings = new Settings { CodeCommentDash = false };
            var session = new TestSession(() => settings) { CodeInput = true, CodeTerminal = true };
            var field = new Field();
            Assert.True(Type(session, command + "\n", field).All(r => !r.Consumed && r.View is null && r.Commits.Count == 0), command);
            Assert.Equal(command + "\n", field.Text);
        }
    }

    [Fact]
    public static void CodeInput_CommentSettingsPreserveStringsPromptsAndManualJapanese()
    {
        var settings = WithoutCodeComments();
        foreach (var prefix in new[] { "x = \"", "x = '", "echo `", "x = \"\"\"\n", "x = '''\n", "> ", "│ > ", "› ", "// \"" })
        {
            var session = new TestSession(() => settings) { CodeInput = true, CodeTerminal = true };
            session.HandleKey(VirtualKeys.Shift, null, true, false, false, false, prefix);
            Assert.True(!session.CodeEnglishAt(prefix), prefix);
            Assert.Equal("いま", Type(session, "ima", new Field(prefix))[^1].View?.Text, prefix);
        }
        foreach (var quote in new[] { '"', '\'', '`' })
        {
            var session = new TestSession(() => settings) { CodeInput = true };
            var field = new Field("x = " + quote);
            Type(session, "ima", field);
            Assert.True(!Type(session, quote.ToString(), field).Single().Consumed, "閉じる引用符はアプリへ渡す");
            Assert.Equal("x = " + quote + "いま" + quote, field.Text);
            Assert.True(session.CodeEnglishAt(field.Text), "閉じた後は英数");
        }
        var manual = new TestSession(() => settings) { CodeInput = true };
        var comment = new Field("// ");
        manual.HandleKey(VirtualKeys.Shift, null, true, false, false, false, comment.Text);
        Assert.True(manual.CodeEnglishAt(comment.Text), "全 OFF でもコメントをコードとして扱う");
        manual.Toggle(comment.Text);
        Type(manual, "ima\n", comment);
        Assert.Equal("// いま", comment.Text, "手動で日本語にして入力できる");
        manual.CaretMoved(VirtualKeys.Left);
        Assert.True(manual.CodeEnglishAt(comment.Text), "キャレットを移動すると英数に戻る");
    }

    [Fact]
    public static void CodeInput_CommentSettingsApplyWithoutRefocusing()
    {
        var settings = new Settings { LiveConversion = false };
        var session = new TestSession(() => settings) { CodeInput = true };
        session.HandleKey(VirtualKeys.Shift, null, true, false, false, false, "// ");
        Assert.True(!session.CodeEnglishAt("// "), "既定は日本語");
        settings = settings.Clone();
        settings.CodeCommentSlash = false;
        Assert.True(session.CodeEnglishAt("// "), "設定を変えると表示も英数に変わる");
        var field = new Field("// ");
        Assert.True(Type(session, "ima", field).All(r => !r.Consumed), "入力も直接通す");
        settings.CodeCommentSlash = true;
        Assert.True(!session.CodeEnglishAt(field.Text), "ON に戻すと同じ入力欄で日本語に戻る");
        Assert.Equal("いま", Type(session, "ima", field)[^1].View?.Text);
    }

    [Fact]
    public static void CodeInput_CommentSettingsKeepOtherMarkersAndBlockBoundaries()
    {
        // OFF の記号の後ろでも、別の ON の記号や文字列を調べる。
        // 次の行も、前の行の OFF の記号の後ろで開いた /* … */ の中 (ターミナルの /* は後に本文が要る)。
        foreach (var terminal in new[] { false, true })
            foreach (var prefix in new[] { "// /* a\n", "# /* a\n", "-- /* a\n", "REM /* a\n", "<!-- /* a\n" })
            {
                var settings = WithoutCodeComments();
                settings.CodeCommentBlock = true;
                var session = new TestSession(() => settings) { CodeInput = true, CodeTerminal = terminal };
                Assert.Equal("いま", Type(session, "ima", new Field(prefix))[^1].View?.Text, $"{prefix}, terminal: {terminal}");
            }
        foreach (var prefix in new[] { "/* */ ", "/*\n */ ", "<!-- --> ", "<!--\n --> " })
        {
            var session = Create();
            session.CodeInput = true;
            Assert.True(Type(session, "ima", new Field(prefix)).All(r => !r.Consumed), "閉じた後は英数: " + prefix);
        }
        foreach (var prefix in new[] { "curl https://x/*\n", "bazel build //src/work/*\n" })
        {
            var settings = new Settings { CodeCommentSlash = false };
            var session = new TestSession(() => settings) { CodeInput = true, CodeTerminal = true };
            Assert.True(Type(session, "ima", new Field(prefix)).All(r => !r.Consumed), "引数の /* は次の行のコメントを始めない: " + prefix);
        }
    }

    private static Settings WithoutCodeComments() => new()
    {
        LiveConversion = false,
        CodeCommentSlash = false,
        CodeCommentHash = false,
        CodeCommentDash = false,
        CodeCommentBlock = false,
        CodeCommentHtml = false,
        CodeCommentRem = false,
    };

    [Fact]
    public static void CodeInput_SlashCommentBodyWithoutSpace()
    {
        foreach (var prefix in new[] { "", " ", "\t", "kome", "kome " })
        {
            var session = Create();
            session.CodeInput = true;
            var field = new Field(prefix);
            Assert.True(Type(session, "//", field).All(r => !r.Consumed), "スラッシュは ASCII のまま");
            Assert.Equal("こめんた", Type(session, "komenta", field)[^1].View?.Text, prefix);
            Assert.Equal(prefix + "//", field.Text, "本文は未確定のまま");
        }
    }

    [Fact]
    public static void CodeInput_HashPrefixSymbolsReachTheEditor()
    {
        foreach (var terminal in new[] { false, true })
            foreach (var prefix in new[] { "", "  ", "\t", "/* 説明 */ ", " /* a */ /* b */ ", "int x;\n  " })
                foreach (var code in new[] { "#!/usr/bin/env bash", "#[derive(Clone)]", "#![allow(unused)]" })
                {
                    var session = Create();
                    session.CodeInput = true;
                    session.CodeTerminal = terminal;
                    var field = new Field(prefix);
                    var results = Type(session, code, field);
                    Assert.True(results.All(r => !r.Consumed && r.View is null && r.Commits.Count == 0), prefix + code);
                    Assert.Equal(prefix + code, field.Text);
                }
    }

    [Fact]
    public static void CodeInput_HashSymbolsInsideTextComposeNormally()
    {
        foreach (var before in new[] { "x #", "# ", "#コメント #", "str = \"word: #", "/* 説明 #", "/* 前の行\n #", "/* 前の行\n */ #", "/* outer\n/* text */ #", "<!-- 説明 --> #" })
            foreach (var key in new[] { "!", "[" })
            {
                var session = Create();
                session.CodeInput = true;
                var result = Type(session, key, new Field(before)).Single();
                Assert.True(result.Consumed && result.View is not null, "本文の記号は未確定入力に入れる: " + before + key);
                if (key == "[") Assert.Equal("「", result.View?.Text, before + key);
            }
        // 未確定の本文を書いているときは、確定済みテキストの末尾が # でも属性の記号にしない。
        var composing = Create();
        composing.CodeInput = true;
        var field = new Field("#");
        Type(composing, "ima", field);
        Assert.True(Type(composing, "[", field).Single().Consumed, "本文の途中の括弧は変換ボックスに入れる");

        // かな配列では [ のキーも本文のかな (JIS の濁点) に使う。
        var kana = new TestSession(() => new Settings { LiveConversion = false, InputStyle = InputStyle.Kana }) { CodeInput = true };
        Assert.True(kana.HandleKey(0xDB, '[', false, false, false, false, "#").Consumed, "かな入力の記号キーは本文に使う");
    }

    [Fact]
    public static void CodeInput_HashRulesRespectCommentSettings()
    {
        // 指令の見出し・診断文は両方で日本語。それ以外の # は上流のコメントの規則を使う。
        (string Before, bool EditorJapanese, bool TerminalJapanese)[] cases =
        [
            ("#", true, false), ("#foo", false, false), ("#region ", true, true),
            ("#error ", true, true), ("#warning ", true, true),
            ("kome #TODO ", false, false), ("kome#コメント", true, false), ("#コメント", true, true), ("# ", true, true),
            ("r#type", false, false), ("#![", false, false), ("#include ", false, false),
        ];
        foreach (var terminal in new[] { false, true })
            foreach (var enabled in new[] { false, true })
                foreach (var (before, editorJapanese, terminalJapanese) in cases)
                {
                    var session = new TestSession(() => new Settings { LiveConversion = false, CodeCommentHash = enabled }) { CodeInput = true, CodeTerminal = terminal };
                    session.HandleKey(VirtualKeys.Shift, null, true, false, false, false, before);
                    var japanese = enabled && (terminal ? terminalJapanese : editorJapanese);
                    Assert.Equal(!japanese, session.CodeEnglishAt(before), $"{before}, hash: {enabled}, terminal: {terminal}");
                    var results = Type(session, "ima", new Field(before));
                    if (japanese) Assert.Equal("いま", results[^1].View?.Text, before);
                    else Assert.True(results.All(r => !r.Consumed && r.View is null), before);
                }
        foreach (var enabled in new[] { false, true })
            foreach (var previous in new[] { "", "int x;\n" })
            {
                // /* … */ が OFF なら、その文字列もコードなので、後ろの # は行頭ではない。
                var session = new TestSession(() => new Settings { LiveConversion = false, CodeCommentBlock = enabled }) { CodeInput = true };
                var message = previous + "/* 説明 */ #region ";
                session.HandleKey(VirtualKeys.Shift, null, true, false, false, false, message);
                Assert.Equal(!enabled, session.CodeEnglishAt(message), message);
                var before = previous + "/* 説明 */ #";
                var result = Type(session, "[", new Field(before)).Single();
                Assert.Equal(!enabled, result.Consumed, before);
            }
    }

    [Fact]
    public static void CodeInput_DirectiveMessagesStartAfterCommittedSpace()
    {
        foreach (var terminal in new[] { false, true })
            foreach (var word in new[] { "include", "define", "TODO", "pragma once", "region", "endregion", "error", "warning", "pragma region", "pragma endregion" })
            {
                var session = Create();
                session.CodeInput = true;
                session.CodeTerminal = terminal;
                // 指令名は確定済みの文字列として渡し、辞書による語の判定とは分ける。
                var field = new Field("#" + word);
                session.HandleKey(VirtualKeys.Shift, null, true, false, false, false, field.Text);
                Assert.True(session.CodeEnglishAt(field.Text), word);
                Assert.True(!Type(session, " ", field).Single().Consumed, "半角空白はアプリへ渡す: " + word);
                var next = Type(session, "ima", field);
                if (word is "region" or "endregion" or "error" or "warning" or "pragma region" or "pragma endregion")
                    Assert.Equal("いま", next[^1].View?.Text, word);
                else
                {
                    Assert.True(next.All(r => !r.Consumed && r.View is null), word);
                    Assert.Equal("#" + word + " ima", field.Text);
                }
            }
    }

    [Fact]
    public static void CodeInput_HashCommentsContinueAfterCommit()
    {
        foreach (var terminal in new[] { false, true })
            foreach (var before in new[] { "#region ", "#error ", "#warning ", "#コメント", "# ", "/* 説明 */ #region " })
            {
                var session = Create();
                session.CodeInput = true;
                session.CodeTerminal = terminal;
                var field = new Field(before);
                Assert.Equal("いま", Type(session, "ima", field)[^1].View?.Text, before);
                Assert.True(Type(session, "\n", field).Single().Consumed, before);
                Assert.Equal(before + "いま", field.Text);
                Assert.Equal("あ", Type(session, "a", field).Single().View?.Text, before);
            }
    }

    [Fact]
    public static void CodeInput_DirectivesFollowExistingCommentBoundaries()
    {
        (string Before, bool EditorJapanese, bool TerminalJapanese)[] cases =
        [
            ("  #region ", true, true), ("/* 説明 */#region ", true, false),
            (" /* a */ /* b */ #region ", true, true),
            ("/*/ abc */ #region ", true, true), ("/*x*/ #region ", true, true),
            ("/* a *//* b */ #region ", true, true),
            ("x #region ", false, true), ("<!-- 説明 --> #region ", false, true),
            ("user@host:~$ #region ", false, true), ("$ #error ", false, true),
            ("user@host:~$ kome #warning ", false, true), ("kome#region ", false, false),
            ("/* 前の行\n */ #region ", false, false),
            ("/* outer\n/* text */ #region ", false, false),
            ("#region_extra ", false, false), ("#warning2 ", false, false), ("#Region ", false, false),
            ("#region\t", false, false), ("#region\u00a0", false, false),
            ("# コメント #region ", true, true), ("str = \"#region ", true, true),
        ];
        foreach (var terminal in new[] { false, true })
            foreach (var (before, editorJapanese, terminalJapanese) in cases)
            {
                var session = Create();
                session.CodeInput = true;
                session.CodeTerminal = terminal;
                session.HandleKey(VirtualKeys.Shift, null, true, false, false, false, before);
                var japanese = terminal ? terminalJapanese : editorJapanese;
                Assert.Equal(!japanese, session.CodeEnglishAt(before), $"{before}, terminal: {terminal}");
                var results = Type(session, "ima", new Field(before));
                if (japanese) Assert.Equal("いま", results[^1].View?.Text, before);
                else Assert.True(results.All(r => !r.Consumed && r.View is null), before);
            }
    }

    [Fact]
    public static void CodeInput_HashRulesAllowManualModeChanges()
    {
        var session = new TestSession(() => new Settings { LiveConversion = false, DirectModeAutoDetect = false }) { CodeInput = true };
        var field = new Field("#TODO ");
        Type(session, "a", field);
        session.Toggle(field.Text);
        Assert.Equal("いま", Type(session, "ima", field)[^1].View?.Text);
        Type(session, "\n", field);
        session.Toggle(field.Text);
        Assert.True(Type(session, "abc", field).All(r => !r.Consumed), "手動でコードの英数入力へ戻す");

        field = new Field("str = \"word: ");
        session.Direct = true;
        Assert.True(Type(session, "#{word}", field).All(r => !r.Consumed), "文字列の中でも手動で直接入力できる");
        session.Direct = false;
        Assert.Equal("いま", Type(session, "ima", field)[^1].View?.Text);
    }

    [Fact]
    public static void CodeInput_ExistingHashCommentsSurviveCaretAndFocusChanges()
    {
        foreach (var comment in new[] { "#こめんと", "#コメント", "#説明", "#ｺﾒﾝﾄ", "#「説明」", "#※注意", "#１つめ", "kome#コメント", "#region Foo", "#error 設定", "#warning 旧形式" })
        {
            var session = Create();
            session.CodeInput = true;
            session.HandleKey(VirtualKeys.Shift, null, true, false, false, false, comment);
            session.Send(new Ime.ImeEvent.CaretMoved(new Ime.ImeCaret { Moved = true, PassedKey = VirtualKeys.Left }), before: comment);
            session.Send(new Ime.ImeEvent.CaretMoved(new Ime.ImeCaret { FocusEntered = true }), before: comment);
            Assert.True(!session.CodeEnglishAt(comment), comment);
            Assert.Equal("いま", Type(session, "ima", new Field(comment))[^1].View?.Text, comment);
            Type(session, "\n", new Field(comment));
            Assert.True(Type(session, "abc", new Field(comment + "\n")).All(r => !r.Consumed), "次の行はコード");
        }
    }

    [Fact]
    public static void CodeInput_DocCommentMarkersRemainAscii()
    {
        // ドキュメントコメント (///・//!) と区切り (//----) の記号はコメントの記号。本文は日英判定する。
        foreach (var sigils in new[] { true, false })
            foreach (var marker in new[] { "///", "//!", "//----", "kome///" })
            {
                var session = new TestSession(() => new Settings { LiveConversion = false, SigilWordsDirect = sigils }) { CodeInput = true };
                var field = new Field();
                Assert.True(Type(session, marker, field).All(r => !r.Consumed), marker);
                Assert.Equal(marker, field.Text);
                Assert.Equal("こめんと", Type(session, "komento", field)[^1].View?.Text, marker);
            }
    }

    [Fact]
    public static void CodeInput_ExistingDirectivesRemainCode()
    {
        foreach (var before in new[] { "#include <stdio.h>", "#include<stdio.h>", "#if(FOO)", "#define NAME", "#TODO ", "#foo", "r#type", "#include日本語", "kome #TODO " })
        {
            var session = Create();
            session.CodeInput = true;
            Assert.True(Type(session, "ima", new Field(before)).All(r => !r.Consumed && r.View is null), before);
            Assert.True(session.CodeEnglishAt(before), before);
        }
    }

    [Fact]
    public static void CodeInput_OtherLineCommentBoundariesRemainTheSame()
    {
        foreach (var input in new[] { "kome--a", "kome-- a", "REMa", "komeREMa", "kome REMa", "kome REM a" })
        {
            var session = Create();
            session.CodeInput = true;
            var field = new Field();
            Assert.True(Type(session, input, field).All(r => !r.Consumed && r.View is null), input);
            Assert.Equal(input, field.Text);
        }
        foreach (var prefix in new[] { "kome --", "kome -- ", "REM ", "--", "-- " })
        {
            var session = Create();
            session.CodeInput = true;
            Assert.Equal("いま", Type(session, prefix + "ima", new Field())[^1].View?.Text, prefix);
        }
    }

    [Fact]
    public static void CodeInput_DashCommentsContinueAfterCommit()
    {
        // #1623: -- の直後に本文を確定しても、続くキーをコードの英数入力に戻さない。
        foreach (var prefix in new[] { "", " ", "\t", "kome ", "kome\t" })
            foreach (var marker in new[] { "--", "-- ", "--\t" })
                foreach (var katakana in new[] { false, true })
                {
                    var session = Create();
                    session.CodeInput = true;
                    var field = new Field(prefix);
                    Assert.True(Type(session, marker, field).All(r => !r.Consumed), prefix + marker);
                    Assert.Equal("こめんと", Type(session, "komento", field)[^1].View?.Text, prefix + marker);
                    if (katakana) session.HandleKey(VirtualKeys.F7, null, false, false, false, false, field.Text);
                    Assert.True(Type(session, "\n", field).Single().Consumed, "最初の Enter は確定だけ");
                    Assert.Equal(prefix + marker + (katakana ? "コメント" : "こめんと"), field.Text);
                    var next = Type(session, "a", field).Single();
                    Assert.True(next.Consumed, "確定直後もコメントの本文を入力する: " + field.Text);
                    Assert.Equal("あ", next.View?.Text, field.Text);
                }
    }

    [Fact]
    public static void CodeInput_ExistingDashCommentsSurviveCaretAndFocusChanges()
    {
        foreach (var prefix in new[] { "--", "--\t", "kome --", "kome\t--", "kome\u00A0--\u00A0" })
            foreach (var body in new[] { "こめんと", "コメント", "「説明」", "※注意", "１つめ", "ｺﾒﾝﾄ" })
            {
                var session = Create();
                session.CodeInput = true;
                var comment = prefix + body;
                session.Send(new Ime.ImeEvent.CaretMoved(new Ime.ImeCaret { Moved = true, PassedKey = VirtualKeys.Left }), before: comment);
                session.Send(new Ime.ImeEvent.CaretMoved(new Ime.ImeCaret { FocusEntered = true }), before: comment);
                Assert.True(!session.CodeEnglishAt(comment), comment);
                Assert.Equal("いま", Type(session, "ima", new Field(comment))[^1].View?.Text, comment);
            }
    }

    [Fact]
    public static void CodeInput_DashCommentsDoNotLeakIntoTheNextLine()
    {
        // 行コメントの本文にある /* などを、次の行に続くコメント・文字列の開始とみなさない。
        foreach (var newline in new[] { "\n", "\r\n" })
            foreach (var prefix in new[] { "--", "kome --", "kome\t--" })
                foreach (var body in new[] { "コメント ", " コメント ", "\tコメント " })
                    foreach (var marker in new[] { "/*", "\"\"\"", "'''", "<!--" })
                    {
                        var session = Create();
                        session.CodeInput = true;
                        var line = prefix + body + marker + newline;
                        Assert.True(Type(session, "ima", new Field(line)).All(r => !r.Consumed), line);
                    }
    }

    [Fact]
    public static void CodeInput_DashOptionsAndDecrementsRemainCode()
    {
        foreach (var before in new[] { "kome--kome", "kome-- kome", "kome--コメント", "kome-- コメント", "kome--\tコメント", "kome --count", "kome\t--count", "--count", "x--;", "x-- 日本語" })
        {
            var session = Create();
            session.CodeInput = true;
            var field = new Field(before);
            var next = Type(session, "a", field).Single();
            Assert.True(!next.Consumed && next.View is null, before);
            Assert.Equal(before + "a", field.Text);
        }
    }

    [Fact]
    public static void CodeInput_CompletionNamesRemainDirect()
    {
        foreach (var prefix in new[] { "", "> ", "// メモ ", "#コメント " })
            foreach (var name in new[] { "/review", "/kensaku", "$skill-name", "@src/app.ts" })
            {
                // コメント内の / は既定では ・。Space で / を選んで確定した後の補完名も維持する。
                var slashInComment = name[0] == '/' && (prefix.StartsWith('#') || prefix.StartsWith("//", StringComparison.Ordinal));
                var session = Create();
                session.CodeInput = true;
                var field = new Field(prefix + (slashInComment ? "/" : ""));
                Assert.True(Type(session, slashInComment ? name[1..] : name, field).All(r => !r.Consumed && r.View is null), prefix + name);
                Assert.Equal(prefix + name, field.Text);
            }
    }

    [Fact]
    public static void CodeInput_HashCommentsDoNotLeakIntoTheNextLine()
    {
        foreach (var newline in new[] { "\n", "\r\n" })
        {
            foreach (var line in new[] { "#こめんと /*", "#コメント \"\"\"", "#説明 '''", "#ｺﾒﾝﾄ <!--" })
            {
                var session = Create();
                session.CodeInput = true;
                Assert.True(Type(session, "ima", new Field(line + newline)).All(r => !r.Consumed), line);
            }
        }
    }

    [Fact]
    public static void CodeInput_SlashCommentBodyStartsWithBracket()
    {
        // // の直後に打った [ は本文の始まりなので、コメントの記号にせず 「 にする。
        var session = Create();
        session.CodeInput = true;
        var field = new Field();
        Type(session, "kome//[setumei]\n", field);
        Assert.Equal("kome//「せつめい」", field.Text);
    }

    [Fact]
    public static void CodeInput_KanaInputAfterSlashCommentTypesKana()
    {
        // かな入力では、// の直後の記号のキーもかなを打つ (; は れ)。
        var session = new TestSession(() => new Settings { LiveConversion = false, InputStyle = InputStyle.Kana }) { CodeInput = true };
        var field = new Field("kome//");
        // JIS 配列の ; のキー (VK_OEM_PLUS)
        var next = session.HandleKey(0xBB, ';', false, false, false, false, field.Text);
        Assert.True(next.Consumed, field.Text);
        Assert.Equal("れ", next.View?.Text);
    }

    [Fact]
    public static void CodeInput_TerminalSlashArgumentsRemainDirect()
    {
        // シェルの // から始まる引数 (Bazel のラベル・Git Bash のパス) はコメントではないので、引数も後ろに続けて打つ語もコードとして直接入力する。
        foreach (var command in new[] { "bazel build //src/main:app ima", "bazel test //tools:koko", "docker run -v //c/work ima" })
        {
            var session = Create();
            session.CodeInput = true;
            session.CodeTerminal = true;
            var field = new Field();
            Assert.True(Type(session, command, field).All(r => !r.Consumed && r.View is null), command);
            Assert.Equal(command, field.Text);
            Assert.True(!Type(session, "\n", field).Single().Consumed, "Enter はアプリに届く: " + command);
        }
        // シェルの # コメントの中の // は、コメントの本文
        var hash = Create();
        hash.CodeInput = true;
        hash.CodeTerminal = true;
        Assert.Equal("いま", Type(hash, "ima", new Field("# //"))[^1].View?.Text);
    }

    [Fact]
    public static void CodeInput_TerminalShellWordsWithCommentMarkersRemainDirect()
    {
        // #1665: ターミナルのシェルの -- のオプションと、語の途中の # (引数の数・長さ・前方一致の削除・基数・flake) は、続けて打つ語も英数のまま入れる。
        foreach (var command in new[]
        {
            "bash --kyouha", "git log --oneline", "--kyouha", "ls\t--all",
            "echo $# ima", "echo ${#name}", "echo ${path#*/} ima", "echo ${path##*/} ima", "echo $((16#ff)) ima", "nix build .#hello",
            "ls src/*.c ima", "ls /*", "cp /*.txt ima",
        })
        {
            var session = Create();
            session.CodeInput = true;
            session.CodeTerminal = true;
            var field = new Field();
            Assert.True(Type(session, command, field).All(r => !r.Consumed && r.View is null), command);
            Assert.Equal(command, field.Text);
        }
        // 語の先頭の記号の後に空白を打てば、コメント (シェル・SQL・Lua) を日本語で書ける。
        foreach (var prefix in new[] { "-- ", "kome -- ", "# ", "ls # ", "## ", "/* ", "int a; /* " })
        {
            var session = Create();
            session.CodeInput = true;
            session.CodeTerminal = true;
            var field = new Field();
            Assert.True(Type(session, prefix, field).All(r => !r.Consumed), prefix);
            Assert.Equal("きょうは", Type(session, "kyouha", field)[^1].View?.Text, prefix);
        }
    }

    [Fact]
    public static void CodeInput_TerminalEditorSlashCommentsComposeJapanese()
    {
        // ターミナルの中のエディター (Vim など) の、空白の後の // コメントは日本語で書く。前の行も含む周辺文字列を返すターミナルでも同じ。
        foreach (var before in new[] { "", "x = 1; ", "int a;\n", "$ ls\n" })
            foreach (var body in new[] { "// ", "//\t" })
            {
                var session = Create();
                session.CodeInput = true;
                session.CodeTerminal = true;
                Assert.Equal("こめんと", Type(session, "komento", new Field(before + body))[^1].View?.Text, before + body);
            }
        // 空白の後の /* で始めたコメントは、次の行も日本語で書く。
        var block = Create();
        block.CodeInput = true;
        block.CodeTerminal = true;
        Assert.Equal("こめんと", Type(block, "komento", new Field("/* 説明\n   "))[^1].View?.Text);
    }

    [Fact]
    public static void CodeInput_TerminalSlashArgumentsDoNotOpenBlocks()
    {
        // 引数の // に続く /* と、ワイルドカードの /* は、次の行まで続くコメントの始まりではない。
        foreach (var before in new[] { "$ gsutil ls gs://bucket/*\n$ ", "$ curl https://example.com/*\n$ ", "int a; // foo /* bar\n", "$ ls src/*.c\n$ ", "$ ls /*\n$ " })
        {
            var session = Create();
            session.CodeInput = true;
            session.CodeTerminal = true;
            Assert.True(Type(session, "ima", new Field(before)).All(r => !r.Consumed && r.View is null), before);
        }
    }

    [Fact]
    public static void CodeInput_KanaInputKeepsTripleSlash()
    {
        // かな入力でも、/// のようにドキュメントコメントの / を続けて打てる (め にしない)。
        var session = new TestSession(() => new Settings { LiveConversion = false, InputStyle = InputStyle.Kana }) { CodeInput = true };
        var field = new Field();
        foreach (var c in "///")
        {
            var r = session.HandleKey(VirtualKeys.Oem2, c, false, false, false, false, field.Text);
            Assert.True(!r.Consumed, field.Text);
            field.Text += c;
        }
        Assert.Equal("///", field.Text);
    }

    [Fact]
    public static void CodeInput_TerminalDirectiveMessagesAfterShellPrompt()
    {
        foreach (var prefix in new[] { "user@host:~$ ", "Last login: Mon Jan  1 00:00:00\nuser@host:~$ " })
            foreach (var word in new[] { "region", "error", "warning" })
            {
                var session = Create();
                session.CodeInput = true;
                session.CodeTerminal = true;
                var field = new Field(prefix);
                Assert.True(Type(session, "#" + word + " ", field).All(r => !r.Consumed), word);
                Assert.Equal("いま", Type(session, "ima", field)[^1].View?.Text, word);
                Type(session, "\n", field);
                Assert.Equal(prefix + "#" + word + " いま", field.Text, word);
                Assert.Equal("あ", Type(session, "a", field).Single().View?.Text, word);
            }
    }

    [Fact]
    public static void CodeInput_TerminalHashSymbolsInsideCommentsComposeNormally()
    {
        foreach (var before in new[] { "user@host:~$ # コメント #", "user@host:~$ #region 見出し #", "// コメント #", "str = \"#" })
            foreach (var symbol in new[] { "!", "[" })
            {
                var session = Create();
                session.CodeInput = true;
                session.CodeTerminal = true;
                var result = Type(session, symbol, new Field(before)).Single();
                Assert.True(result.Consumed && result.View is not null, before + symbol);
            }
    }

    [Fact]
    public static void CodeInput_TerminalWithoutSurroundingTextRecognizesDirectiveMessages()
    {
        foreach (var before in new string?[] { null, "" })
            foreach (var word in new[] { "region", "error", "warning" })
            {
                var session = Create();
                session.CodeInput = true;
                session.CodeTerminal = true;
                Assert.True(Type(session, "#" + word, before).All(r => !r.Consumed), word);
                Assert.True(!session.HandleKey(VirtualKeys.Space, ' ', false, false, false, false, before).Consumed, word);
                Assert.Equal("いま", Type(session, "ima", before)[^1].View?.Text, word);
            }
    }

    [Fact]
    public static void CodeInput_TerminalWithoutSurroundingTextContinuesLineComments()
    {
        // ターミナルのコメントは、記号の後に空白を打った時点で始まる
        foreach (var marker in new[] { "# ", "// " })
        {
            var session = Create();
            session.CodeInput = true;
            session.CodeTerminal = true;
            // フロントは Space の文字も渡す (覚えた行に空白を入れる)
            foreach (var c in marker)
                Assert.True(!session.HandleKey(c == ' ' ? VirtualKeys.Space : KeyOf(c).Vk, c, false, false, false, false).Consumed, marker);
            Assert.Equal("こめんと", Type(session, "komento")[^1].View?.Text, marker);
            session.HandleKey(VirtualKeys.F7, null, false, false, false, false);
            var commit = Type(session, "\n").Single();
            Assert.True(commit.Consumed, "最初の Enter は確定");
            Assert.Equal("コメント", commit.Commits.Single().Text);
            Assert.Equal("あ", Type(session, "a").Single().View?.Text, marker);
            Type(session, "\n");
            Assert.True(!Type(session, "\n").Single().Consumed, "次の Enter は改行");
            Assert.True(Type(session, "ima").All(r => !r.Consumed), "改行後はコード");
        }
    }

    [Fact]
    public static void CodeInput_UrlSchemesRemainCode()
    {
        // #1623: http:// の // はコメントではない。
        foreach (var input in new[] { "curl http://example.com/a", "curl HTTPS://example.com", "open file:///tmp/a", "x=git+ssh://a", "aws s3 cp s3://bucket/a", "curl -x socks5://localhost", "curl http://a/b//", "gsutil ls gs://bucket/*", "open https://en.wikipedia.org/wiki/Foo_(bar)/*" })
        {
            var session = Create();
            session.CodeInput = true;
            var field = new Field();
            Assert.True(Type(session, input, field).All(r => !r.Consumed && r.View is null), input);
            Assert.Equal(input, field.Text);
            Assert.True(Type(session, " ima", field).All(r => !r.Consumed && r.View is null), input);
        }
        // URL の後ろや前のコメント、引用符の中は今までどおり日本語。
        foreach (var before in new[] { "curl http://a // ", "curl http://a #", "background: url(https://example.com/a.png);/* ", "x = 1 // http://a ", "s = \"http://a " })
        {
            var session = Create();
            session.CodeInput = true;
            Assert.Equal("いま", Type(session, "ima", new Field(before))[^1].View?.Text, before);
        }
        // URL の中の /* (ワイルドカード) は複数行コメントの始まりではない。次の行はコードのまま。
        foreach (var before in new[] { "gsutil ls gs://bucket/*\n", "origins:\n  - https://example.com/*\n  - ", "const a = `https://x/*`;\n", "a { background: url(https://x/*); }\n" })
        {
            var session = Create();
            session.CodeInput = true;
            Assert.True(Type(session, "ima", new Field(before)).All(r => !r.Consumed && r.View is null), before);
        }
    }

    [Fact]
    public static void EnglishSentence_RemainsEnglish()
    {
        var session = Create();
        var results = Type(session, "I want to go to the park\n");
        Assert.Equal("I want to go to the park", string.Concat(results.SelectMany(r => r.Commits).Select(e => e.Text)));
    }

    [Fact]
    public static void JoinedFarewell_RemainsEnglish()
    {
        var session = Create();
        var results = Type(session, "seeyouagain\n");
        Assert.Equal("seeyouagain", string.Concat(results.SelectMany(r => r.Commits).Select(e => e.Text)));
    }

    [Fact]
    public static void EnglishVerb_ConjugationDoesNotCrossRomajiTokens()
    {
        foreach (var (input, expected) in new[] {
            ("reflectsareta", "reflectされた"), ("reflectsita", "reflectした"),
            ("reflectsaseru", "reflectさせる"), ("reflected", "reflected"), ("reflects", "reflects") })
        {
            var session = new TestSession(() => new Settings(), detector: CompositionDetector.CreateDefault());
            var results = Type(session, input + "\n");
            Assert.Equal(expected, string.Concat(results.SelectMany(r => r.Commits).Select(e => e.Text)));
        }
    }

    [Fact]
    public static void SpaceAroundEnglish_ForgetsOwnCommitAfterKeyPassedToTheApp()
    {
        // 設定「英単語の前後に半角スペース」: アプリに通したキー (BackSpace・改行・空白) の後は、前に確定した文字がキャレットの前に
        // あるとは限らない。入力欄が前の文字を教えてくれなくても (readable = false)、消した後・行の先頭・空白の後に空白を足さない。
        foreach (var readable in new[] { true, false })
        {
            foreach (var (steps, expected) in new (string[] Steps, string Expected)[]
            {
                // 報告された例: 打って、すべて消して、同じものを打つ
                (["githubnipushsuru\n", new string('\b', "GitHub に push する".Length), "githubnipushsuru\n"], "GitHub に push する"),
                (["pushsuru\n", "\n", "github\n"], "push する\nGitHub"),
                (["github\n", " ", "ni\n"], "GitHub に"),
                (["pushsuru\n", " ", "github\n"], "push する GitHub"),
                // 続けて確定したときは、前に確定した文字との間に入れる
                (["github\n", "ni\n", "push\n", "suru\n"], "GitHub に push する"),
                (["pushsuru\n", "github\n"], "push する GitHub"),
            })
            {
                var detector = CompositionDetector.CreateDefault();
                var session = new TestSession(() => new Settings { SpaceAroundEnglish = true, LiveConversion = false }, detector: detector);
                var document = "";
                foreach (var c in string.Concat(steps))
                {
                    var (vk, ch, shift) = KeyOf(c);
                    var result = session.HandleKey(vk, ch, shift, false, false, false, readable ? document : null);
                    foreach (var edit in result.Commits) document = document[..^Math.Min(edit.DeleteBefore, document.Length)] + edit.Text;
                    if (!result.Consumed) document = c == '\b' ? document[..^Math.Min(1, document.Length)] : document + c;
                }
                Assert.Equal(expected, document, $"{string.Concat(steps).Replace("\n", "⏎").Replace("\b", "⌫")} (前の文字を{(readable ? "読める" : "読めない")})");
            }
        }
    }

    [Fact]
    public static void LanguageContext_ForgetsOwnCommitAfterKeyPassedToTheApp()
    {
        // アプリに通したキーで前の確定を消した後は、前の確定が英語だったか日本語だったかも判定に持ち越さない
        // (入力欄が空になったと分かるときも、前の文字を読めないときも、打ち始めと同じ判定にする)。
        foreach (var readable in new[] { true, false })
        {
            foreach (var (steps, expected) in new (string[] Steps, string Expected)[]
            {
                (["sore\n"], "それ"),
                (["hello\n", "\b\b\b\b\b", "sore\n"], "それ"),
                (["tone\n"], "tone"),
                (["suru\n", "\b\b", "tone\n"], "tone"),
                // 続けて確定したときは、前の確定の言語を使う
                (["hello\n", "sore\n"], "hellosore"),
                (["suru\n", "tone\n"], "するとね"),
            })
            {
                var detector = CompositionDetector.CreateDefault();
                var session = new TestSession(() => new Settings { LiveConversion = false }, detector: detector);
                var document = "";
                foreach (var c in string.Concat(steps))
                {
                    var (vk, ch, shift) = KeyOf(c);
                    var result = session.HandleKey(vk, ch, shift, false, false, false, readable ? document : null);
                    foreach (var edit in result.Commits) document = document[..^Math.Min(edit.DeleteBefore, document.Length)] + edit.Text;
                    if (!result.Consumed) document = c == '\b' ? document[..^Math.Min(1, document.Length)] : document + c;
                }
                Assert.Equal(expected, document, $"{string.Concat(steps).Replace("\n", "⏎").Replace("\b", "⌫")} (前の文字を{(readable ? "読める" : "読めない")})");
            }
        }
    }

    [Fact]
    public static void Misspelling_IsExposedAndCorrected()
    {
        var session = new TestSession(() => new Settings(), services: new CompositionServices { Misspellings = MisspellingDictionary.Load(null) });
        Assert.True(Type(session, "buresureddo")[^1].View?.Suggestion?.Contains("ブレスレット") == true, "Mac に修正候補を返す");
        var result = session.HandleKey(VirtualKeys.Tab, null, false, false, false, false);
        Assert.Equal("ぶれすれっと", result.View?.Text);
    }

    [Fact]
    public static void SigilWord_PassesToTheAppUntilSpace()
    {
        // #193: 先頭の @review は打つたびにアプリへ渡し (補完を選べるように)、空白の後は日本語に戻る。
        // 文章の入力欄の先頭の / は ・ として変換ボックスに入れる ので、@ で確かめる。
        var session = Create();
        var field = new Field();
        Assert.True(Type(session, "@review", field).All(r => !r.Consumed && r.View is null), "@review はそのままアプリへ");
        Assert.True(!Type(session, " ", field)[0].Consumed, "空白もアプリへ");
        Assert.Equal("きょう", Type(session, "kyou", field)[^1].View?.Text);
        // google を確定した後の空白に続く @ も。
        session = Create();
        field = new Field();
        Type(session, "google ", field);
        Assert.True(Type(session, "@file", field).All(r => !r.Consumed), "空白の後の @file はアプリへ");
        Assert.True(Type(session, "@file", (string?)null).All(r => r.Consumed), "キャレットの前を読めなければ普通の入力");
    }

    [Fact]
    public static void SlashAtStart_IsMiddleDotInText()
    {
        // 文章の入力欄の先頭の / は ・。Space で / にして名前を打つと、/ を確定して名前はアプリへ。
        var session = Create();
        var field = new Field();
        Assert.Equal("・", Type(session, "/", field)[0].View?.Text);
        Assert.Equal("/", Type(session, " ", field)[0].View?.Text);
        var help = Type(session, "help", field);
        Assert.True(help[0].Commits.Single().Text == "/" && help.All(r => !r.Consumed && r.View is null), "/ を確定して help はアプリへ");
        // Discord は空の入力欄でも、キャレットの前に U+FEFF を返す。
        session = Create();
        Assert.Equal("・", Type(session, "/", before: "\uFEFF")[0].View?.Text);
        // /help を送信した後 (Enter は Meltype IME を通らない) の空の欄では、日本語に戻る。
        Type(session, " ");
        Type(session, "help", new Field("/"));
        Assert.Equal("きょう", Type(session, "kyou", before: "\uFEFF")[^1].View?.Text);
        // コードの入力欄では、今までどおりアプリへ。
        session = Create();
        session.CodeInput = true;
        Assert.True(Type(session, "/help", before: "").All(r => !r.Consumed), "コードの /help はアプリへ");
        // コードの入力欄でも、コメント・文字列の中は ・。
        session = Create();
        session.CodeInput = true;
        Assert.Equal("・", Type(session, "/", before: "// メモ ")[0].View?.Text);
        session = Create();
        session.CodeInput = true;
        Assert.Equal("・", Type(session, "/", before: "var text = \"メモ ")[0].View?.Text);
        // ターミナルの AI の入力行 (Claude Code の「> 」の後) は /command を打つ所なので、今までどおりアプリへ。
        session = Create();
        session.CodeInput = true;
        Assert.True(Type(session, "/help", new Field("> ")).All(r => !r.Consumed), "AI の入力行の /help はアプリへ");
        // 打ち始めの / が変換ボックスに入らなかったら (英数でアプリに通した)、後で日本語の後ろに打った / を ・ にしない。
        session = Create();
        session.Direct = true;
        Assert.True(!Type(session, "/", before: "")[0].Consumed, "英数の / はアプリへ");
        session.Direct = false;
        Assert.Equal("/", Type(session, "/", before: "あ")[0].View?.Text);
    }

    [Fact]
    public static void SigilWord_EndsWhenSpaceReachedTheAppDirectly()
    {
        // #242: Meltype IME は変換中でないときの Space・Enter を Meltype.exe に送らず、アプリに通す。
        // @xyz の後の空白・改行はキャレットの前の文字で分かるので、そこで普通の入力に戻る (ずっと素通しにならない)
        foreach (var before in new[] { "@xyz ", "@xyz\r\n", "@xyz\n" })
        {
            var session = Create();
            Assert.True(Type(session, "@xyz", new Field()).All(r => !r.Consumed), "@xyz はアプリへ");
            Assert.Equal("きょう", Type(session, "kyou", before)[^1].View?.Text, before);
        }
        // 名前の途中 (前が名前の文字) なら今までどおりアプリへ
        var typing = Create();
        Assert.True(!Type(typing, "z", before: "@xy")[0].Consumed, "名前の続きはアプリへ");
        // 空白の後の 2 つ目の @file も、そのままアプリへ
        typing = Create();
        Assert.True(!Type(typing, "@", before: "@xyz ")[0].Consumed, "空白の後の @ はアプリへ");
    }

    [Fact]
    public static void SigilWord_UsesTextBeforeCaret()
    {
        // キャレットの前の文字を教えてもらえば、それで決める (taro@ は対象外、"> " の後は対象)。
        var session = Create();
        Assert.True(Type(session, "@", before: "taro")[0].Consumed, "前が英字なら @ は変換ボックスへ");
        session = Create();
        session.HandleKey(VirtualKeys.Left, null, false, false, false, false);
        Assert.True(!Type(session, "@", before: "> ")[0].Consumed, "前が空白なら @ はアプリへ");
        // 打ったキーは覚えず、フロントが渡す前の文字だけで決める (空は入力欄の先頭)
        session = Create();
        session.Direct = true;
        Type(session, "taro");
        session.Direct = false;
        Assert.True(!Type(session, "@", before: "")[0].Consumed, "入力欄の先頭の @ はアプリへ");
    }

    [Fact]
    public static void PrivateField_RemembersNothing()
    {
        // #511: 入力を覚えないように求める入力欄 (ブラウザーのシークレット / InPrivate ウィンドウ) では、選び直した変換を覚えない
        var history = new ConversionHistory(null);
        TestSession Session() => new(() => new Settings { LiveConversion = false },
            services: new CompositionServices { History = history, Candidates = CandidateDictionary.Load(null) });
        void ChooseHashi(TestSession session)
        {
            var view = Type(session, "hashiwo ")[^1].View!;
            var index = view.Candidates.ToList().IndexOf("箸を");
            Assert.True(index > 0, string.Join(",", view.Candidates));
            for (var i = 0; i < index; i++) Type(session, " ");
            Assert.Equal("箸を", Type(session, "\n")[^1].Commits.Single().Text);
        }

        var session = Session();
        session.Private = true;
        ChooseHashi(session);
        Assert.True(history.Get("はしを") is null, "プライベートの入力欄では覚えない");

        // ふつうの入力欄に戻れば覚える
        session.Private = false;
        ChooseHashi(session);
        Assert.Equal("箸を", history.Get("はしを"));
    }
    [Fact]
    public static void Runtime_ReloadsChangedConfigInOpenSession()
    {
        // Mac・Linux 版は、設定画面が別のプロセスで config.json を書く。開いたままの入力欄 (IBus はエンジンを入力欄で使い回す) でも、次のキーから効く
        var directory = Path.Combine(Path.GetTempPath(), "meltype-session-reload-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var runtime = new MeltypeRuntime(directory);
            var parts = runtime.SessionParts(new TypingHarness.FakeConverter(), null, _ => null);
            var session = new TestSession(parts, () => runtime.Settings.Current);
            Assert.Equal("ね、", Type(session, "ne,\n")[^1].Commits.Single().Text, "既定の句読点");
            var config = Path.Combine(directory, "config.json");
            File.WriteAllText(config, $"{{ \"SettingsVersion\": {Settings.CurrentVersion}, \"Punctuation\": \"FullWidthCommaPeriod\" }}");
            // 同じ時刻に書かれても読み直すことは保証しないので、時刻を進める
            File.SetLastWriteTimeUtc(config, DateTime.UtcNow.AddSeconds(1));
            // 更新時刻を見るのは SettingsFile.CheckIntervalMs に 1 回 (間隔は SettingsFileTests で確かめる)
            Thread.Sleep(TimeSpan.FromMilliseconds(SettingsFile.CheckIntervalMs + 100));
            Assert.Equal("ね，", Type(session, "ne,\n")[^1].Commits.Single().Text, "書き換えた config.json の句読点");
            var other = new TestSession(parts, () => runtime.Settings.Current);
            Assert.Equal("ね，", Type(other, "ne,\n")[^1].Commits.Single().Text, "後から開いた入力欄も同じ設定");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public static void Runtime_SessionsShareLearning()
    {
        // 入力欄 (セッション) が 2 つあっても、学習データは 1 つ。B で選び直して保存しても、A で選び直したものが消えない
        var directory = Path.Combine(Path.GetTempPath(), "meltype-session-share-" + Guid.NewGuid().ToString("N"));
        try
        {
            IReadOnlyList<string> More(string reading) => reading switch
            {
                "かわ" => ["川", "皮", "河"],
                "あつい" => ["熱い", "暑い", "厚い"],
                _ => [],
            };
            using var runtime = new MeltypeRuntime(directory);
            var parts = runtime.SessionParts(new TypingHarness.FakeConverter(), (reading, _) => More(reading), _ => null);
            var a = new TestSession(parts, () => runtime.Settings.Current);
            var b = new TestSession(parts, () => runtime.Settings.Current);
            void Choose(TestSession session, string typed, string word)
            {
                var view = Type(session, typed + " ")[^1].View;
                Assert.True(view?.Candidates.Contains(word) == true, $"{typed}: {string.Join(",", view?.Candidates ?? [])}");
                session.SelectCandidate(view!.Candidates.ToList().IndexOf(word));
                Assert.Equal(word, Type(session, "\n")[0].Commits.Single().Text, typed);
            }
            Choose(a, "kawa", "皮");
            Choose(b, "atsui", "暑い");

            var saved = new ConversionHistory(Path.Combine(directory, "conversions.json"));
            Assert.Equal("皮", saved.Get("かわ"), "A で覚えたものが B の保存で消えない");
            Assert.Equal("暑い", saved.Get("あつい"));
            // 次に作った入力欄でも、A・B で覚えたものを使う
            var c = new TestSession(parts, () => runtime.Settings.Current);
            Assert.Equal("皮", Type(c, "kawa ")[^1].View?.Candidates[0]);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
