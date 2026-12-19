// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Ime;
using Meltype.Learning;

namespace Meltype.Tests;

public static class MemoryPersistenceTests
{
    [Fact]
    public static void MemoryFiles_ReadLegacySchemasAndPreserveEntriesAfterSaving()
    {
        using var directory = new TempDirectory();
        // Count / Explicit の無い旧版の学習データも受け入れる。
        var languagesPath = directory.Write("languages.json", "{\"sushi\":{\"English\":true,\"Used\":\"2026-10-07T00:00:00Z\"}}");
        var conversionsPath = directory.Write("conversions.json", "{\"すし\":{\"Text\":\"鮨\",\"Used\":\"2026-10-07T00:00:00Z\"}}");
        var translationsPath = directory.Write("translations.json", "{\"すし\":{\"sushi\":2}}");
        var languages = new LanguageMemory(languagesPath);
        var conversions = new ConversionHistory(conversionsPath);
        var translations = new ChoiceCounts(translationsPath, "英訳の学習データ");
        Assert.Equal(true, languages.Get("sushi"));
        Assert.Equal("鮨", conversions.Get("すし"));
        Assert.Equal(2, translations.Get("すし").Single().Count);

        languages.Remember("cafe", english: false, explicitChoice: true);
        conversions.Remember("くらいど", "クラウド");
        translations.Remember("すし", "sushi");

        var restoredLanguages = new LanguageMemory(languagesPath);
        var restoredConversions = new ConversionHistory(conversionsPath);
        Assert.Equal(true, restoredLanguages.Get("sushi"));
        Assert.Equal(false, restoredLanguages.Get("cafe"));
        Assert.Equal("鮨", restoredConversions.Get("すし"));
        Assert.Equal("クラウド", restoredConversions.Get("くらいど"));
        Assert.Equal(3, new ChoiceCounts(translationsPath, "英訳の学習データ").Get("すし").Single().Count);
    }

    [Fact]
    public static void OneCharacterSymbolConversion_IsKeptAfterRestart()
    {
        // 数字・記号の 1 文字 (1 → ①) は覚えるので、読み直しても残す。1 文字のかな (き → 記) は前の版が覚えていても使わない。
        using var directory = new TempDirectory();
        var path = directory.Write("conversions.json", "{\"1\":{\"Text\":\"①\",\"Used\":\"2026-10-07T00:00:00Z\"},\"き\":{\"Text\":\"記\",\"Used\":\"2026-10-07T00:00:00Z\"}}");
        var history = new ConversionHistory(path);
        Assert.Equal("①", history.Get("1"), "数字 1 文字の学習は残る");
        Assert.Equal(null, history.Get("き"), "かな 1 文字の学習は使わない");
    }

    [Fact]
    public static void StaleWords_AreNotRemembered()
    {
        // 日時・版から作る語は、どの入口から覚えさせても覚えない。予測変換の候補を確定したときの学習で判定が抜けていた (#2885)
        var history = new ConversionHistory(null);
        history.Remember("あした", "2026/11/11");
        history.Remember("ばーじょん", "Meltype-1.8.0");
        history.Remember("きょう", "京");
        Assert.Null(history.Get("あした"));
        Assert.Null(history.Get("ばーじょん"));
        Assert.Equal("京", history.Get("きょう"));

        var phrases = new PhraseHistory(null);
        phrases.Remember("きょうは", "2026/11/10は");
        phrases.Remember("ばーじょん", "Meltype-1.8.0");
        phrases.Remember("きょうは", "今日は");
        Assert.Equal("今日は", string.Join(",", phrases.StartingWith("きょ")));
        Assert.Equal("", string.Join(",", phrases.StartingWith("ばー")));
    }

    [Fact]
    public static void BrokenMemoryFiles_AreCopiedToBroken_AndKeptAfterSaving()
    {
        // 読めないファイルは .broken に残す。読めないまま空で動き、次の保存で上書きしても元の中身は .broken に残る。
        using var directory = new TempDirectory();
        const string broken = "{\"sig\":\"--\\n雪代\",";
        var snippetsPath = directory.Write("snippets.json", broken);
        var languagesPath = directory.Write("languages.json", broken);
        var conversionsPath = directory.Write("conversions.json", broken);
        var translationsPath = directory.Write("translations.json", broken);

        var snippets = new SnippetStore(snippetsPath);
        var languages = new LanguageMemory(languagesPath);
        var conversions = new ConversionHistory(conversionsPath);
        var translations = new ChoiceCounts(translationsPath, "英訳の学習データ");
        snippets.Set("ty", "ありがとうございます。");
        languages.Remember("cafe", english: false, explicitChoice: true);
        conversions.Remember("くらいど", "クラウド");
        translations.Remember("すし", "sushi");

        foreach (var path in new[] { snippetsPath, languagesPath, conversionsPath, translationsPath })
        {
            Assert.True(File.Exists(path + ".broken"), $"{Path.GetFileName(path)} を .broken に残す");
            Assert.Equal(broken, File.ReadAllText(path + ".broken"));
        }
        Assert.Equal("ありがとうございます。", new SnippetStore(snippetsPath).Get("ty"));
    }

    [Fact]
    public static void ForgetSince_RemovesOnlyRecentEntries_AndTheyStayGoneAfterReload()
    {
        // #277: 最近覚えたものだけを忘れる。忘れたものは読み込み直しても戻らない (再利用されない)
        using var directory = new TempDirectory();
        // 昨日覚えたもの
        var languagesPath = directory.Write("languages.json", "{\"api\":{\"English\":true,\"Used\":\"2026-10-01T00:00:00Z\",\"Count\":2,\"Explicit\":true}}");
        var conversionsPath = directory.Write("conversions.json", "{\"はし\":{\"Text\":\"箸\",\"Used\":\"2026-10-01T00:00:00Z\"}}");
        var phrasesPath = directory.Write("phrases.txt", $"きょうは\t今日は\t1\t{new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc).Ticks}\n");
        var translationsPath = directory.File("translations.json");
        var languages = new LanguageMemory(languagesPath);
        var conversions = new ConversionHistory(conversionsPath);
        var phrases = new PhraseHistory(phrasesPath);
        var since = DateTime.UtcNow.AddMinutes(-1);
        // 今覚えたもの
        languages.Remember("ok", english: true, explicitChoice: true);
        conversions.Remember("かみ", "紙");
        phrases.Remember("あしたは", "明日は");

        Assert.Equal(1, languages.ForgetSince(since));
        Assert.Equal(1, conversions.ForgetSince(since));
        Assert.Equal(1, phrases.ForgetSince(since));
        Assert.Equal(0, conversions.ForgetSince(since), "2 回目は何も無い");

        var reloadedLanguages = new LanguageMemory(languagesPath);
        var reloadedConversions = new ConversionHistory(conversionsPath);
        var reloadedPhrases = new PhraseHistory(phrasesPath);
        Assert.Equal(null, reloadedLanguages.Get("ok"), "最近の語は戻らない");
        Assert.Null(reloadedConversions.Get("かみ"));
        Assert.True(!reloadedPhrases.StartingWith("あし").Any(), "最近の語句は戻らない");
        Assert.Equal(true, reloadedLanguages.Get("api"), "前に覚えたものは残す");
        Assert.Equal("箸", reloadedConversions.Get("はし"));
        Assert.True(reloadedPhrases.StartingWith("きょ").Contains("今日は"), "前に覚えた語句は残す");

        // 英訳の記録も、リセットで消して読み込み直しても戻らない
        var translations = new ChoiceCounts(translationsPath, "英訳の学習データ");
        translations.Remember("すし", "sushi");
        translations.Clear();
        Assert.True(new ChoiceCounts(translationsPath, "英訳の学習データ").Get("すし").Count == 0, "英訳の記録を消す");
    }

    [Fact]
    public static void CountsForDeleteConfirmation_MatchWhatForgetSinceAndResetDelete()
    {
        // 削除前の確認ダイアログの件数 (CountSince / Count) は、実際に消える件数と一致させる
        using var directory = new TempDirectory();
        // 昨日覚えたもの
        directory.Write("languages.json", "{\"api\":{\"English\":true,\"Used\":\"2026-10-01T00:00:00Z\",\"Count\":2,\"Explicit\":true}}");
        directory.Write("conversions.json", "{\"はし\":{\"Text\":\"箸\",\"Used\":\"2026-10-01T00:00:00Z\"}}");
        directory.Write("phrases.txt", $"きょうは\t今日は\t1\t{new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc).Ticks}\n");
        directory.Write("translations.json", "{\"すし\":{\"sushi\":2,\"鮨\":1}}");
        directory.Write("utility-formats.json", "{\"date\":{\"yyyy/MM/dd\":1}}");
        // 前の版が覚えた入力欄ごとの入力モード。読まないので件数に入らず、Reset で消す
        directory.Write("fieldmodes.json", "{\"アプリ\\tクラス\":true}");
        var data = new LearningData(directory.Path);
        var since = DateTime.UtcNow.AddMinutes(-1);
        // 今覚えたもの (英訳・ユーティリティ変換の書式は時刻を持たないので、件数にだけ入る)
        data.LanguageMemory.Remember("ok", english: true, explicitChoice: true);
        data.History.Remember("かみ", "紙");
        data.Phrases.Remember("あしたは", "明日は");
        data.Translations.Remember("あめ", "雨");
        data.UtilityFormats.Remember("time", "HH:mm");

        Assert.Equal(1, data.LanguageMemory.CountSince(since));
        Assert.Equal(1, data.History.CountSince(since));
        Assert.Equal(1, data.Phrases.CountSince(since));
        Assert.Equal(3, data.CountSince(since), "ForgetSince で消える件数");
        // 英訳は読み×選んだ語の組で数える (すしの sushi・鮨と、あめの雨で 3 件)
        Assert.Equal(3, data.Translations.Count);
        Assert.Equal(2, data.UtilityFormats.Count);
        Assert.Equal(11, data.Count, "Reset で消えるすべての記録の数");

        Assert.Equal(3, data.ForgetSince(since));
        Assert.Equal(0, data.CountSince(since));
        Assert.Equal(8, data.Reset(), "残りのすべての記録を消す");
        Assert.Equal(0, data.Count);
        Assert.False(File.Exists(Path.Combine(directory.Path, "fieldmodes.json")), "前の版の入力欄ごとの入力モードも消す");
        Assert.Equal(0, data.Reset(), "2 回目は何も無い");
        Assert.Equal(0, new LearningData(directory.Path).Count, "読み込み直しても戻らない");
    }
}
