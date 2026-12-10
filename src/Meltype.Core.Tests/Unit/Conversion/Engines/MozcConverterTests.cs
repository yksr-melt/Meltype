// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Text;
using Meltype.Conversion;
using Meltype.Conversion.Engines;

namespace Meltype.Tests;

/// <summary>Mozc の変換ヘルパーの起動・起動し直し (本物の Mozc の代わりに、同じプロセスで答える <see cref="FakeMozcHelper"/> を使う)。</summary>
public static class MozcConverterTests
{
    [Fact]
    public static void Mozc_ConvertReturnsTheCandidatesReceivedWithEachClause()
    {
        // 入力中の文節の候補は、ライブ変換と一緒に届いたこの候補から作る (候補のために別の要求を出さない)
        using var mozc = FakeMozcHelper.Converter();
        var plain = new ConversionRequest("かわいいね", null);
        Assert.Equal("可愛い", mozc.Convert(plain)![0].Candidates![0]);
        Assert.Equal("かわいい", mozc.Convert(plain with { Before = "猫は" })![0].Candidates![0]);
    }

    [Fact]
    public static void Mozc_UserDictionaryArrivingBeforeTheAnswerIsRead_ConvertsAgain()
    {
        // ユーザー辞書を渡すと控えを捨てる。ワーカーが答えを控えてから、待っていた変換が控えを読むまでの間に渡されると、
        // 答えを待つ変換 (Deadline なし) が null を返していた (RuntimeTests.MissingZenzai_ConvertsWithInProcessMozc が負荷の高いときに落ちた)
        using var mozc = new MozcConverter(new FakeMozcHelper(FakeMozcHelper.Answer));
        var sent = false;
        mozc.ResultReady += () =>
        {
            if (sent) return;
            sent = true;
            mozc.SetUserDictionary([("めるたいぷ", "Meltype", "名詞")]);
        };
        Assert.True(mozc.ConvertClauses("きょう", null) is [{ Text: "今日" }]);
        Assert.True(sent);
    }

    [Fact]
    public static void Mozc_StartsInBackground_AndDoesNotWaitForIt()
    {
        using var mozc = FakeMozcHelper.Converter();

        // 起動しているあいだ (READY を待っているあいだ) の変換は、待たずに null を返す (呼び出し側はかなのまま見せる)
        mozc.WarmUp();
        var watch = Stopwatch.StartNew();
        Assert.True(mozc.ConvertClauses("あ", null, deadline: 0) is null, "起動を待たない");
        Assert.True(watch.ElapsedMilliseconds < 500, $"起動を待たない ({watch.ElapsedMilliseconds}ms)");
        Assert.True(WaitConverted(mozc, "い"), "起動したら変換する");

        // ヘルパーが落ちたら、起動し直しを待たずに null を返し、起動し直したらまた変換する
        Assert.True(mozc.ConvertClauses("おちる", null, deadline: Environment.TickCount64 + 5000) is null, "落ちた");
        watch.Restart();
        Assert.True(mozc.ConvertClauses("う", null, deadline: 0) is null, "起動し直しを待たない");
        Assert.True(watch.ElapsedMilliseconds < 500, $"起動し直しを待たない ({watch.ElapsedMilliseconds}ms)");
        Assert.True(WaitConverted(mozc, "え"), "起動し直したら変換する");
        Assert.True(mozc.IsAvailable, "起動し直せたので使える");
    }

    [Fact]
    public static void Mozc_Reading_AsksTheHelper()
    {
        using var mozc = FakeMozcHelper.Converter();
        Assert.Equal("かんじ", mozc.Reading("漢字"));
        Assert.True(mozc.Reading("読めない") is null, "逆変換できなければ null");
        Assert.True(mozc.IsAvailable, "逆変換できなくても使える");
        // かなだけの文字列はヘルパーに聞かずにひらがなにする
        var hybrid = new HybridConverter(mozc);
        Assert.Equal("めるたいぷ", hybrid.Reading("メルタイプ"));
        Assert.Equal("かんじ", hybrid.Reading("漢字"));
    }


    [Fact]
    public static void Mozc_Cached_DoesNotAskTheHelper()
    {
        // 見せる答えを探すだけの問い合わせは、ヘルパーへの依頼を出さない (出すと、最後の 1 件だけを処理するワーカーで、本当に要る依頼を上書きする)
        var helper = new FakeMozcHelper((_, reading) => reading + "\x1f" + reading.ToUpperInvariant());
        using var mozc = new MozcConverter(helper);
        Assert.True(mozc.Cached(new ConversionRequest("かな", null)) is null, "控えに無ければ null");
        Assert.Equal(0, helper.Requests.Count(r => r.StartsWith("C\t", StringComparison.Ordinal)));

        Assert.True(mozc.Convert(new ConversionRequest("かな", null)) is not null, "ふつうの問い合わせは答えを待つ");
        var requests = helper.Requests.Count;
        Assert.True(mozc.Cached(new ConversionRequest("かな", null)) is not null, "控えにあれば返す");
        Assert.Equal(requests, helper.Requests.Count);
    }

    [Fact]
    public static void Hybrid_Require_UsesMozcWhenZenzaiCannotAnswer()
    {
        // Zenzai を使わない設定・入っていない PC では、ライブ変換の表示 (ZenzaiUse.Require) も Mozc の答えを見せる
        var helper = new FakeMozcHelper((_, reading) => reading + "\x1f漢字");
        using var mozc = new MozcConverter(helper);
        using var zenzai = new ZenzaiConverter("/no/such/llama-server", "/no/such.gguf", "/no/such/zenzai-servers");
        var request = new ConversionRequest("かんじ", null) { Zenzai = ZenzaiUse.Require };
        Assert.Equal("漢字", new HybridConverter(mozc, () => zenzai).Convert(request)?[0].Text);
        Assert.Equal("漢字", new HybridConverter(mozc).Convert(request)?[0].Text);
    }

    [Fact]
    public static void Mozc_Context_DoesNotChangeClauseBoundaries()
    {
        // 報告: 記号等 がどうしても 機強盗 になる (前に「記号等」があると Mozc が き|ごうとう と区切る)。文脈で区切りが変わるなら文脈なしの結果を使う
        var helper = new FakeMozcHelper((context, reading) => context.Contains("記号等") ? "き\x1f気\x1eごうとう\x1f強盗" : "きごう\x1f記号\x1eとう\x1f等");
        using var mozc = new MozcConverter(helper);
        Assert.Equal("記号|等", string.Join("|", mozc.ConvertClauses("きごうとう", "文章を「記号等」含め、")!.Select(c => c.Text)));
        // 区切りが同じなら、文脈付きの結果 (漢字の選び方だけが文脈で変わる)
        var same = new FakeMozcHelper((context, reading) => context.Length > 0 ? "あつい\x1f厚い" : "あつい\x1f暑い");
        using var book = new MozcConverter(same);
        Assert.Equal("厚い", book.ConvertClauses("あつい", "この本は")![0].Text);
    }

    [Fact]
    public static void ZenzaiAnswer_DropsReadingNotTypedYet()
    {
        // Issue #1511: - の後の にゅうりょ を、Zenzai が 入力 と続きまで補って変換する。実際の Mozc の候補と逆変換の読み
        var helper = new FakeMozcHelper(
            (_, reading) => reading switch
            {
                "ぶんぴ" => "ぶんぴ\x1f分泌",
                "せっていをへんこ" => "せっていを\x1f設定を\x1eへん\x1f変\x1eこ\x1f娘",
                _ => reading + '\x1f' + reading,
            },
            text => text switch { "入力" => "にゅうりょく", "設定を変更" => "せっていをへんこう", "設定を" => "せっていを", "分泌" => "ぶんぴつ", _ => "" });
        using var mozc = new MozcConverter(helper);
        Assert.Equal("にゅうりょ", ZenzaiConverter.DropUntypedReading(mozc, "にゅうりょ", "入力"), "打っていない く まで補った答え");
        Assert.Equal("設定をへんこ", ZenzaiConverter.DropUntypedReading(mozc, "せっていをへんこ", "設定を変更"), "打ち終えた前の文節は変換したまま");
        Assert.Equal("入力", ZenzaiConverter.DropUntypedReading(mozc, "にゅうりょく", "入力"), "打ち終えた語");
        Assert.Equal("分泌", ZenzaiConverter.DropUntypedReading(mozc, "ぶんぴ", "分泌"), "逆変換の読みが長くても、Mozc の候補にある");
    }

    [Fact]
    public static void Mozc_GetsTheSentenceAsContext()
    {
        var helper = new FakeMozcHelper((_, reading) => reading + '\x1f' + reading);
        using var mozc = new MozcConverter(helper);
        mozc.ConvertClauses("になってしまう", "〇〇");
        Assert.True(helper.Requests.Contains("C\t〇〇\tになってしまう"), "○ などの記号も日本語の文脈として渡す: " + string.Join(" / ", helper.Requests));
        mozc.ConvertClauses("になってしまう", "Hello, ");
        Assert.Equal("C\t\tになってしまう", helper.Requests[^1], "英語の後ろは文脈なし");
        mozc.ConvertClauses("になってしまう", null);
        Assert.Equal("C\t\tになってしまう", helper.Requests[^1], "前の文脈が無ければ文脈なし");
    }

    private static bool WaitConverted(MozcConverter mozc, string reading)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 10000)
        {
            if (mozc.ConvertClauses(reading, null) is { Count: 1 } clauses && clauses[0].Text == reading) return true;
            Thread.Sleep(50);
        }
        return false;
    }
}
