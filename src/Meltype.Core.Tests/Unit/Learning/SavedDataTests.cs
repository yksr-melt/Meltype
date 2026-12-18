// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Learning;

namespace Meltype.Tests;

/// <summary>手で書き換えた・細工したバックアップから戻した学習データを読んでも、入力・変換が止まらない。</summary>
public static class SavedDataTests
{
    [Fact]
    public static void LanguageMemory_NullValue_IsDropped()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("saved.json", "{\"sushi\":null,\"api\":{\"English\":true,\"Count\":2,\"Explicit\":true}}");
        var memory = new LanguageMemory(path);
        Assert.True(memory.Get("sushi") is null, "null の語は覚えていない");
        Assert.Equal(true, memory.Get("api"), "ほかの語は読む");
    }

    [Fact]
    public static void LanguageMemory_OldContextualEntry_IsDropped()
    {
        // 前の版は、前の文脈ごとに分けて覚えた語に印 (@e: 英語の後・@j: 日本語の後) を付けていた
        using var directory = new TempDirectory();
        var path = directory.Write("saved.json", "{\"nw@e\":{\"English\":true,\"Count\":2,\"Explicit\":true},\"nw@j\":{\"English\":false,\"Count\":2,\"Explicit\":true},\"api\":{\"English\":true,\"Count\":2,\"Explicit\":true}}");
        var memory = new LanguageMemory(path);
        Assert.True(memory.Get("nw") is null, "文脈ごとに覚えた語は使わない");
        Assert.Equal("api", string.Join(",", memory.Entries().Select(e => e.Word)), "一覧にも出さない");
    }

    [Fact]
    public static void TranslationHistory_NullValue_IsDropped()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("saved.json", "{\"すし\":null,\"りんご\":{\"apple\":2}}");
        var history = new ChoiceCounts(path, "英訳の学習データ");
        Assert.Empty(history.Get("すし"));
        Assert.Equal("apple", history.Get("りんご")[0].Word);
    }

    [Fact]
    public static void ConversionHistory_NullValue_IsDropped()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("saved.json", "{\"きしゃ\":null,\"かんじ\":{\"Text\":null},\"きょう\":{\"Text\":\"今日\"}}");
        var history = new ConversionHistory(path);
        Assert.True(history.Get("きしゃ") is null, "null の読みは覚えていない");
        Assert.True(history.Get("かんじ") is null, "Text が null の読みは覚えていない");
        Assert.Equal("今日", history.Get("きょう"), "ほかの読みは読む");
    }

    [Fact]
    public static void ConversionHistory_OldSymbolReading_IsReadAsTyped()
    {
        // 前の版は、記号だけの読みを日本語の中の形 (？ ’) で覚えていた。今の版は打った半角 (? ') の読みで引く
        using var directory = new TempDirectory();
        var history = new ConversionHistory(directory.Write("saved.json", "{\"？\":{\"Text\":\"⁉\"},\"’’\":{\"Text\":\"〃\"},\"きょう！\":{\"Text\":\"今日！\"},\"*\":{\"Text\":\"※\"}}"));
        Assert.Equal("⁉", history.Get("?"));
        Assert.Equal("〃", history.Get("''"));
        Assert.Equal("今日！", history.Get("きょう！"), "かなと一緒の読みはそのまま");
        Assert.Equal("※", history.Get("*"), "今の版の読みはそのまま");
    }
}
