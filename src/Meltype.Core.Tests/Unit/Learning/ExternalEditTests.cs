// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Dictionary;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;

namespace Meltype.Tests;

/// <summary>入力している Meltype と別のプロセス (設定アプリ) が、同じ学習データ・定型文を書き換える。</summary>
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
        var snippetsPath = directory.File("snippets.json");
        var phrasesPath = directory.File("phrases.txt");
        var snippets = new SnippetStore(snippetsPath);
        snippets.Set("sig", "署名");
        var phrases = new PhraseHistory(phrasesPath);
        phrases.Remember("きょうは", "今日は");
        Tick();

        new SnippetStore(snippetsPath).Set("ty", "ありがとうございます");
        var other = new PhraseHistory(phrasesPath);
        other.Remember("あしたは", "明日は");
        Tick();
        using (new FileStream(snippetsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (new FileStream(phrasesPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            snippets.Refresh();
            phrases.Refresh();
            Assert.Equal("署名", snippets.Get("sig"), "読めないあいだは前の定型文のまま");
            Assert.Equal(null, snippets.Get("ty"), "読めないあいだは読み直さない");
            Assert.Equal(1, phrases.Count, "読めないあいだは前の学習のまま");
            snippets.Set("new", "新しい");
        }
        Assert.Equal("ありがとうございます", new SnippetStore(snippetsPath).Get("ty"), "読めなかったファイルを上書きしない");
        Assert.True(!File.Exists(snippetsPath + ".broken") && !File.Exists(phrasesPath + ".broken"), "壊れていないので .broken に残さない");
        snippets.Refresh();
        phrases.Refresh();
        Assert.Equal("ありがとうございます", snippets.Get("ty"), "読めるようになったら読み直す");
        Assert.Equal(2, phrases.Count, "読めるようになったら読み直す");
    }

    [Fact]
    public static void BrokenSnippets_KeepTheSnippetsInUse()
    {
        // 動いているあいだにファイルが壊れても、使っている定型文は消さない (壊れたファイルは .broken に残る)
        using var directory = new TempDirectory();
        var path = directory.File("snippets.json");
        var snippets = new SnippetStore(path);
        snippets.Set("sig", "署名");
        Tick();
        File.WriteAllText(path, "{\"sig\":\"署");
        snippets.Refresh();
        Assert.Equal("署名", snippets.Get("sig"), "壊れたファイルを読んでも、前の定型文のまま");
        Assert.True(File.Exists(path + ".broken"), "壊れたファイルは .broken に残す");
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

    [Fact]
    public static void KeyCountThatCannotBeReadAtStart_IsNotOverwritten()
    {
        // 起動したときに読めなかった打鍵数を、0 から数えた数で上書きしない
        using var directory = new TempDirectory();
        var path = directory.Write("keycount.json", "{\"Total\":12345}");
        KeyCounter counter;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            counter = new KeyCounter(path);
            counter.Count(0, 'a', DateTime.Today);
            counter.Save();
        }
        Assert.Equal(12345L, new KeyCounter(path).Total, "読めないあいだは保存しない");
        counter.Save();
        Assert.Equal(12346L, new KeyCounter(path).Total, "読めるようになったら、読めなかったあいだに数えた分も足して保存する");
    }

    [Fact]
    public static void KeyCountEditedByAnotherProcess_IsReloadedAndNotOverwritten()
    {
        using var directory = new TempDirectory();
        var ime = KeyCounter.Open(directory.Path);
        ime.Count(0, 'a', DateTime.Today);
        ime.Save();
        Tick();

        var app = KeyCounter.Open(directory.Path);
        Assert.Equal(1L, app.Total, "設定アプリは入力している Meltype が保存した打鍵数を読む");
        ime.Count(0, 'b', DateTime.Today);
        Assert.Equal(12L, app.Import("a=5\nb=7\n").Total);

        ime.Count(0, 'c', DateTime.Today);
        ime.Save();
        Assert.Equal(15L, KeyCounter.Open(directory.Path).Total, "設定アプリで取り込んだ分を、入力している Meltype の保存で消さない");
        Assert.Equal(15L, ime.Total, "入力している Meltype も取り込んだ分を読み直す");

        ime.Count(0, 'd', DateTime.Today);
        app.Reset();
        ime.Save();
        app.Refresh();
        Assert.Equal(1L, app.Total, "リセットした打鍵数を書き戻さず、まだ保存していなかった 1 打だけ足す");
    }

    [Fact]
    public static void KeyCountsSavedByTwoProcesses_AreBothKept()
    {
        // Mac・Linux は、アプリごとに入力している Meltype のプロセスが分かれることがある
        using var directory = new TempDirectory();
        var first = KeyCounter.Open(directory.Path);
        var second = KeyCounter.Open(directory.Path);
        first.Count(0, 'a', DateTime.Today);
        second.Count(0, 'b', DateTime.Today);
        second.Count(0, 'c', DateTime.Today);
        first.Save();
        second.Save();
        Assert.Equal(3L, KeyCounter.Open(directory.Path).Total);
    }

    [Fact]
    public static void KeyCountResetThatCannotBeSaved_Throws()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("keycount.json", "{\"Total\":12345}");
        var app = new KeyCounter(path);
        using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<IOException>(app.Reset);
        Assert.Equal(12345L, new KeyCounter(path).Total, "保存できなかったリセットは、ファイルを変えない");
    }

    [Fact]
    public static void SnippetsEditedByAnotherProcess_AreReloadedAndKept()
    {
        using var directory = new TempDirectory();
        var path = directory.File("snippets.json");
        var ime = new SnippetStore(path);
        ime.Set("sig", "署名");
        Tick();

        var app = new SnippetStore(path);
        app.Set("ty", "ありがとうございます");
        app.Remove("sig");
        Tick();
        ime.Refresh();
        Assert.Equal("ありがとうございます", ime.Get("ty"), "設定アプリで足した定型文を読み直す");
        Assert.Equal(null, ime.Get("sig"), "設定アプリで消した定型文を読み直す");

        app.Set("pr", "レビューお願いします");
        Tick();
        // 読み直す前に編集しても、設定アプリで足した定型文を消さない
        ime.Set("mt", "Meltype");
        var saved = new SnippetStore(path);
        Assert.Equal("レビューお願いします", saved.Get("pr"), "ほかのプロセスで足した定型文を残す");
        Assert.Equal("Meltype", saved.Get("mt"));
    }
}
