// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using Meltype.Dictionary;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Conversion.Engines;
using Meltype.Conversion.Utility;
using Meltype.Conversion;
using Meltype.Detection;
using Meltype.Diagnostics;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;
using Meltype.Libraries.Chars;
using Meltype.Notation;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

/// <summary>ユーザー辞書の登録・編集の検査と、Android の設定画面からの頼み (<see cref="UserDictionaryRequests"/>)。</summary>
public static class UserDictionaryEditTests
{
    [Fact]
    public static void Word_PreservesSpacesAcrossRegistrationEditingAndReload()
    {
        using var directory = new TempDirectory();
        var path = directory.File("userdict.txt");
        var dictionary = new UserDictionary(path, builtIn: false);
        Assert.Null(dictionary.Add(" から ", " → "));
        var saved = new UserDictionary(path, builtIn: false).Words.Single();
        Assert.Equal("から", saved.Reading);
        Assert.Equal(" → ", saved.Word);
        Assert.Null(dictionary.Edit(saved, "から", "→ "));
        Assert.Equal("→ ", new UserDictionary(path, builtIn: false).Words.Single().Word);
        Assert.True(dictionary.Add("から", "  ") is not null, "空白だけの単語は登録しない");
    }

    [Fact]
    public static void ReadingStartingWithHash_IsRefusedBecauseTheLineWouldBeAComment()
    {
        // #123 を登録できたことにすると、保存した行は次に読むときにコメントとして飛ばされ、一覧にも変換にも出ない
        using var directory = new TempDirectory();
        var path = directory.File("userdict.txt");
        var dictionary = new UserDictionary(path, builtIn: false);
        Assert.Equal("読みの先頭に # は使えません。", dictionary.Add("#123", "番号"));
        Assert.Equal("読みの先頭に # は使えません。", dictionary.Add(" #123", "番号"), "前後の空白を除いてから見る");
        Assert.Equal(null, dictionary.Add("ばんごう#", "番号#"), "# が途中・単語にあるのは使える");
        Assert.Equal(0, dictionary.AddRange([new UserWord("#1", "一")]), "取り込みでも飛ばす");
        Assert.Equal("ばんごう#", string.Join(" ", new UserDictionary(path, builtIn: false).Words.Select(w => w.Reading)), "登録できた語は読み直しても残る");
    }

    [Fact]
    public static void Edit_KeepsThePartOfSpeechAndThePosition()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("userdict.txt", "めるたいぷ\tMeltype\nはしる\t走る\t動詞ラ行五段\nしの\t紫乃\n");
        var dictionary = new UserDictionary(path, builtIn: false);
        Assert.Null(dictionary.Edit(new UserWord("はしる", "走る", "動詞ラ行五段"), "はしる", "奔る"));
        var words = new UserDictionary(path, builtIn: false).Words;
        Assert.Equal("めるたいぷ:Meltype:名詞 はしる:奔る:動詞ラ行五段 しの:紫乃:名詞", string.Join(" ", words.Select(w => $"{w.Reading}:{w.Word}:{w.Pos}")));
    }

    [Fact]
    public static void Edit_RefusesDuplicatesMissingWordsAndTheSameChecksAsAdd()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("userdict.txt", "めるたいぷ\tMeltype\nめるたいぷ\tメルタイプ\n");
        var dictionary = new UserDictionary(path, builtIn: false);
        var katakana = new UserWord("めるたいぷ", "メルタイプ");
        Assert.Equal("同じ読みと単語は、もう登録しています。", dictionary.Edit(katakana, "めるたいぷ", "Meltype"));
        Assert.Equal("読みの先頭に # は使えません。", dictionary.Edit(katakana, "#めるたいぷ", "メルタイプ"));
        Assert.Equal("単語を入力してください。", dictionary.Edit(katakana, "めるたいぷ", " "));
        Assert.Equal("直す語が見つかりません。ほかの画面で変えられたかもしれません。", dictionary.Edit(new UserWord("ない", "無い"), "ない", "無"));
        Assert.Equal(null, dictionary.Edit(katakana, "めるたいぷ", "メルタイプ"), "変えなければ何もしない");
        Assert.Equal(2, new UserDictionary(path, builtIn: false).Count);
    }

    [Fact]
    public static void Requests_ListAddEditRemove()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("userdict.txt", "﻿# コメント\nはしる\t走る\t動詞ラ行五段\n");
        using var listed = Handle(directory.Path, """{"op":"list"}""");
        Assert.Equal("はしる:走る:動詞ラ行五段", Words(listed), "品詞の列とコメント・BOM を Core と同じく読む");
        using var added = Handle(directory.Path, """{"op":"add","reading":"しの","word":"紫乃"}""");
        Assert.Equal(JsonValueKind.Null, added.RootElement.GetProperty("error").ValueKind);
        Assert.Equal(2, added.RootElement.GetProperty("words").GetArrayLength());
        using var refused = Handle(directory.Path, """{"op":"add","reading":"#1","word":"一"}""");
        Assert.Equal("読みの先頭に # は使えません。", refused.RootElement.GetProperty("error").GetString());
        using var edited = Handle(directory.Path, """{"op":"edit","target":{"reading":"はしる","word":"走る","pos":"動詞ラ行五段"},"reading":"はしる","word":"奔る"}""");
        Assert.Equal("はしる:奔る:動詞ラ行五段 しの:紫乃:名詞", Words(edited));
        using var removed = Handle(directory.Path, """{"op":"remove","target":{"reading":"しの","word":"紫乃","pos":"名詞"}}""");
        Assert.Equal(1, removed.RootElement.GetProperty("words").GetArrayLength());
        Assert.Equal("はしる\t奔る\t動詞ラ行五段", File.ReadAllLines(path)[1], "Core と同じ形で保存する");
        // 分類の付いた語も、一覧で受け取ったまま (分類も付けて) 頼めば直せる・消せる (#856)
        File.AppendAllText(path, "しの\t紫乃\t名詞\t人名\n");
        using var categorized = Handle(directory.Path, """{"op":"edit","target":{"reading":"しの","word":"紫乃","pos":"名詞","category":"人名"},"reading":"しの","word":"志乃"}""");
        Assert.Equal(JsonValueKind.Null, categorized.RootElement.GetProperty("error").ValueKind);
        Assert.Equal("しの\t志乃\t名詞\t人名", File.ReadAllLines(path).Last(), "分類はそのまま");
        using var removedCategorized = Handle(directory.Path, """{"op":"remove","target":{"reading":"しの","word":"志乃","pos":"名詞","category":"人名"}}""");
        Assert.Equal(1, removedCategorized.RootElement.GetProperty("words").GetArrayLength());
        using var broken = Handle(directory.Path, "{");
        Assert.Equal("頼みを読めませんでした。", broken.RootElement.GetProperty("error").GetString());
    }

    private static string Words(JsonDocument response) =>
        string.Join(" ", response.RootElement.GetProperty("words").EnumerateArray().Select(w => $"{w.GetProperty("reading").GetString()}:{w.GetProperty("word").GetString()}:{w.GetProperty("pos").GetString()}"));

    private static JsonDocument Handle(string directory, string request) => JsonDocument.Parse(UserDictionaryRequests.Handle(directory, request));

    // #710
    [Fact]
    public static void UserDictionaryAcceptsOneCharacterReading()
    {
        var dictionary = new UserDictionary(null);
        Assert.True(dictionary.Add("お", "お父さん") is null, "1 文字の読みも登録できる");
        Assert.True(dictionary.Add("", "記") is not null, "空の読みは登録できない");
        Assert.Equal("お父さん", dictionary.EngineWords().Words.Single(w => w.Reading == "お").Word, "Mozc に渡す");
    }
}
