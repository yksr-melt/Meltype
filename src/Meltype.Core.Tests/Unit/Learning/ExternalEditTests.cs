// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Dictionary;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;

namespace Meltype.Tests;

/// <summary>入力している Meltype と別のプロセス (設定アプリ) が、同じ学習データを書き換える。</summary>
public static class ExternalEditTests
{
    // ファイルの更新時刻は OS の粗い時計 (Linux は数ミリ秒刻み) で付くので、2 つのプロセスの書き込みの間を空ける (実際は人の操作の間が空く)
    private static void Tick() => Thread.Sleep(30);

    [Fact]
    public static void LearningForgottenByAnotherProcess_IsNotWrittenBack()
    {
        using var directory = new TempDirectory();
        var ime = new LearningData(directory.Path);
        ime.LanguageMemory.Remember("kyoto", english: true, explicitChoice: true);
        ime.History.Remember("はし", "箸");
        ime.Phrases.Remember("きょうは", "今日は");
        ime.Translations.Remember("すし", "sushi");
        Tick();

        var app = new LearningData(directory.Path);
        Assert.Equal("kyoto", app.Languages().Single().Word, "設定アプリは入力している Meltype が保存した学習を読む");
        app.ForgetLanguages(["kyoto"]);
        app.ForgetConversion("はし");
        Tick();

        // 入力している Meltype は、読み直す前に覚えたものを保存しようとしても、消した語を書き戻さない
        ime.LanguageMemory.Remember("osaka", english: true, explicitChoice: true);
        ime.History.Remember("かき", "柿");
        Assert.Equal(null, new LearningData(directory.Path).LanguageMemory.Get("kyoto"), "設定アプリで消した語を書き戻さない");
        Assert.Equal(null, new LearningData(directory.Path).History.Get("はし"), "設定アプリで消した変換を書き戻さない");
        Assert.Equal(null, ime.LanguageMemory.Get("kyoto"), "入力している Meltype も消した語を使わない");
        Assert.Equal(null, ime.History.Get("はし"), "入力している Meltype も消した変換を使わない");

        ime.History.Remember("かき", "柿");
        Tick();
        new LearningData(directory.Path).Reset();
        Tick();
        ime.Refresh();
        Assert.Equal(null, ime.History.Get("かき"), "リセットを読み直す");
        Assert.True(!ime.Phrases.StartingWith("きょ").Any(), "リセットを読み直す");
        Assert.True(ime.Translations.Get("すし").Count == 0, "リセットを読み直す");
    }

    [Fact]
    public static void FilesThatCannotBeReadForAWhile_KeepTheirContents()
    {
        // ほかのプロセスが開いていて一時的に読めないだけなら、中身を空にせず、.broken にも残さない。読めるようになったら読み直す。
        using var directory = new TempDirectory();
        var phrasesPath = directory.File("phrases.txt");
        var phrases = new PhraseHistory(phrasesPath);
        phrases.Remember("きょうは", "今日は");
        Tick();

        var other = new PhraseHistory(phrasesPath);
        other.Remember("あしたは", "明日は");
        Tick();
        using (new FileStream(phrasesPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            phrases.Refresh();
            Assert.Equal(1, phrases.Count, "読めないあいだは前の学習のまま");
        }
        Assert.True(!File.Exists(phrasesPath + ".broken"), "壊れていないので .broken に残さない");
        phrases.Refresh();
        Assert.Equal(2, phrases.Count, "読めるようになったら読み直す");
    }

    [Fact]
    public static void BrokenConversionHistory_KeepsTheLearningInUse()
    {
        // 動いているあいだにファイルが壊れても、学習を空にしない (空にすると、次の保存で空の中身を書く)
        using var directory = new TempDirectory();
        var path = directory.Write("conversions.json", "{\"きょう\":{\"Text\":\"今日\"}}");
        var history = new ConversionHistory(path);
        Tick();
        File.WriteAllText(path, "{\"きょう\":{\"Text\":\"今");
        history.Refresh();
        Assert.Equal("今日", history.Get("きょう"), "壊れたファイルを読んでも、前の学習のまま");
        Assert.True(File.Exists(path + ".broken"), "壊れたファイルは .broken に残す");
    }
}
