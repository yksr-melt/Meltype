// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using System.Reflection;
using System.Text;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Learning;

namespace Meltype.Tests;

public static class LearningSaveTests
{
    [Fact]
    public static void DeferredSaves_WriteLaterAndOnFlush()
    {
        using var directory = new TempDirectory();
        var time = new FakeTimeProvider();
        var saves = new LearningSaves(TimeSpan.FromSeconds(2), time);
        var languages = new LanguageMemory(directory.File("languages.json"), saves);
        var conversions = new ConversionHistory(directory.File("conversions.json"), saves);
        var phrases = new PhraseHistory(directory.File("phrases.txt"), saves);
        var translations = new ChoiceCounts(directory.File("translations.json"), "英訳の学習データ", saves);

        languages.Remember("cafe", english: false, explicitChoice: true);
        conversions.Remember("くらいど", "クラウド");
        phrases.Remember("きょうは", "今日は");
        translations.Remember("すし", "sushi");
        Assert.True(Directory.GetFiles(directory.Path).Length == 0, "確定したときにはまだ書かない");

        saves.FlushAll();
        Assert.Equal(false, new LanguageMemory(directory.File("languages.json")).Get("cafe"));
        Assert.Equal("クラウド", new ConversionHistory(directory.File("conversions.json")).Get("くらいど"));
        Assert.Equal("今日は", new PhraseHistory(directory.File("phrases.txt")).StartingWith("きょ").Single());
        Assert.Equal(1, new ChoiceCounts(directory.File("translations.json"), "英訳の学習データ").Get("すし").Single().Count);

        conversions.Remember("すし", "鮨");
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(null, new ConversionHistory(directory.File("conversions.json")).Get("すし"), "Delay まではまだ書かない");
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("鮨", new ConversionHistory(directory.File("conversions.json")).Get("すし"), "Delay たてば書く");

        conversions.Remember("てんき", "天気");
        conversions.Clear();
        Assert.Equal(null, new ConversionHistory(directory.File("conversions.json")).Get("すし"), "リセットはすぐに書く");
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(null, new ConversionHistory(directory.File("conversions.json")).Get("てんき"), "リセットの前の分を後から書き戻さない");

        languages.Remember("kyoto", english: true, explicitChoice: true);
        conversions.Remember("やま", "山");
        saves.FlushAll();
        languages.Remove(["kyoto"]);
        conversions.Forget("やま");
        Assert.Equal(null, new LanguageMemory(directory.File("languages.json")).Get("kyoto"), "一覧から消したらすぐに書く");
        Assert.Equal(null, new ConversionHistory(directory.File("conversions.json")).Get("やま"), "一覧から消したらすぐに書く");

        phrases.Remember("あしたは", "明日は");
        saves.FlushAll();
        Assert.Equal("明日は", phrases.StartingWith("あし").Single());
        Assert.Equal(1, phrases.Forget("明日は"));
        Assert.True(!phrases.StartingWith("あし").Any(), "Delete で消した候補を、索引から出さない");
        Assert.True(!new PhraseHistory(directory.File("phrases.txt")).StartingWith("あし").Any(), "Delete で消したらすぐに書く");

        // 書けなかった分は、次の FlushAll で書く
        Directory.CreateDirectory(directory.File("conversions.json.tmp"));
        conversions.Remember("うみ", "海");
        saves.FlushAll();
        Assert.Null(new ConversionHistory(directory.File("conversions.json")).Get("うみ"));
        Directory.Delete(directory.File("conversions.json.tmp"));
        saves.FlushAll();
        Assert.Equal("海", new ConversionHistory(directory.File("conversions.json")).Get("うみ"), "書けなかった分を後で書く");
        Directory.CreateDirectory(directory.File("conversions.json.tmp"));
        conversions.Forget("うみ");
        Directory.Delete(directory.File("conversions.json.tmp"));
        saves.FlushAll();
        Assert.Equal(null, new ConversionHistory(directory.File("conversions.json")).Get("うみ"), "書けなかった削除を後で書く");
    }

    [Fact]
    public static void FlushAll_WaitsForTimerWrite()
    {
        using var directory = new TempDirectory();
        var time = new FakeTimeProvider();
        var saves = new LearningSaves(TimeSpan.FromMilliseconds(20), time);
        try
        {
            var path = directory.File("conversions.json");
            var history = new ConversionHistory(path, saves);
            for (var i = 0; i < 4900; i++) history.Remember("よみ" + i, "語" + i);
            saves.FlushAll();
            // タイマーが書いている途中に FlushAll を呼んでも、戻ったときには書き終わっている
            for (var round = 0; round < 60; round++)
            {
                history.Remember("さいご" + round, "最後");
                // 偽の時計を進めたスレッドでタイマーが書く。その途中に FlushAll を呼ぶ
                var writing = Task.Run(() => time.Advance(saves.Delay));
                saves.FlushAll();
                Assert.Equal("最後", new ConversionHistory(path).Get("さいご" + round), $"{round} 回目");
                writing.Wait();
            }
        }
        finally
        {
            saves.FlushAll();
        }
    }

    [Fact]
    public static void PhrasePrediction_SameAsScanningAllPhrases()
    {
        using var directory = new TempDirectory();
        // 回数・日時が同じもの (並べ替えで差の無いもの) を混ぜる
        var random = new Random(7);
        var lines = new StringBuilder();
        string[] heads = ["き", "きょ", "きょう", "きょうは", "あ", "あし", "あした", "か", "かい", "かいぎ"];
        for (var i = 0; i < 600; i++)
        {
            var reading = heads[random.Next(heads.Length)] + new string((char)random.Next('ぁ', 'ゖ'), random.Next(0, 3));
            lines.Append(CultureInfo.InvariantCulture, $"{reading}\t語{i}\t{random.Next(1, 4)}\t{random.Next(1, 5)}\n");
        }
        var path = directory.Write("phrases.txt", lines.ToString());
        var phrases = new PhraseHistory(path);
        for (var round = 0; round < 3; round++)
        {
            foreach (var prefix in heads.Concat(["", "きょうはい", "ん"]))
            {
                Assert.Equal(string.Join("|", ScanPhrases(phrases, prefix)), string.Join("|", phrases.StartingWith(prefix)), $"「{prefix}」");
            }
            phrases.Remember("きょうはいい", "今日はいい" + round);
            phrases.Remember(heads[round], "語0");
        }
    }

    [Fact]
    public static void ConversionPrediction_SameAsScanningAllEntries()
    {
        using var directory = new TempDirectory();
        var random = new Random(11);
        string[] heads = ["か", "かい", "かいぎ", "て", "てん", "てんき"];
        var json = new StringBuilder("{");
        for (var i = 0; i < 400; i++)
        {
            var reading = heads[random.Next(heads.Length)] + new string((char)random.Next('ぁ', 'ゖ'), random.Next(0, 3)) + i;
            json.Append(CultureInfo.InvariantCulture, $"{(i > 0 ? "," : "")}\"{reading}\":{{\"Text\":\"語{i}\",\"Used\":\"2026-10-0{random.Next(1, 4)}T00:00:00Z\"}}");
        }
        var path = directory.Write("conversions.json", json.Append('}').ToString());
        var history = new ConversionHistory(path);
        for (var round = 0; round < 3; round++)
        {
            foreach (var prefix in heads.Concat(["", "かいぎし", "ん"]))
            {
                var expected = history.Entries().Where(e => e.Reading.Length > prefix.Length && e.Reading.StartsWith(prefix, StringComparison.Ordinal)).Select(e => e.Text);
                Assert.Equal(string.Join("|", expected), string.Join("|", history.TextsStartingWith(prefix)), $"「{prefix}」");
            }
            history.Remember("かいぎしつ" + round, "会議室");
            history.Forget(history.Entries()[^1].Reading);
        }
    }

    // 索引を作る前の StartingWith と同じ探し方
    private static IEnumerable<string> ScanPhrases(PhraseHistory phrases, string prefix)
    {
        var entries = (Dictionary<(string Reading, string Text), (int Count, long Used)>)typeof(PhraseHistory)
            .GetField("_entries", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(phrases)!;
        return entries.Where(e => e.Key.Reading.Length > prefix.Length && e.Key.Reading.StartsWith(prefix, StringComparison.Ordinal))
            .OrderByDescending(e => e.Value.Count).ThenByDescending(e => e.Value.Used)
            .Select(e => e.Key.Text);
    }
}
