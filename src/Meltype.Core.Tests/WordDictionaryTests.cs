// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Libraries.Lexicon;

namespace Meltype.Tests;

public static class WordDictionaryTests
{
    [Fact]
    public static void EmbeddedDictionaries_ParseWithoutDuplicateSurfaces()
    {
        // 表記の重複はファイルの中なら Parse が例外にする。ここではファイルをまたぐ重複を見る
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in WordDictionary.EmbeddedNames)
        {
            foreach (var word in WordDictionary.ReadEmbedded(name))
            {
                Assert.True(owners.TryAdd(word.Surface, name), $"「{word.Surface}」が {owners.GetValueOrDefault(word.Surface)} と {name} にある");
            }
        }
    }

    [Fact]
    public static void Parse_ReadsWordAndReadingFacts()
    {
        var words = WordDictionary.Parse("test.txt", string.Join('\n',
            "# コメント",
            "",
            "ChatGPT\tCLASS NOUN\tSPELLING chatgpt\tREADING ちゃっとじーぴーてぃー\tREADING ちゃっぴー SHORTENED",
            "氣\tCLASS NOUN\tVARIANT\tREADING き",
            "上\tCLASS NOUN\tREADING うえ\tREADING かみ RARE\r",
            "Louis Vuitton\tCLASS PROPER_NOUN\tSPELLING louis vuitton\tREADING るいゔぃとん"));
        Assert.Equal(
            [
                new Word("ChatGPT", WordClass.Noun, "chatgpt", false, [new("ちゃっとじーぴーてぃー", false, false, false), new("ちゃっぴー", true, false, false)]),
                new Word("氣", WordClass.Noun, null, true, [new("き", false, false, false)]),
                new Word("上", WordClass.Noun, null, false, [new("うえ", false, false, false), new("かみ", false, false, true)]),
                new Word("Louis Vuitton", WordClass.ProperNoun, "louis vuitton", false, [new("るいゔぃとん", false, false, false)]),
            ],
            words,
            (a, b) => a.Surface == b.Surface && a.Class == b.Class && a.Spelling == b.Spelling && a.Variant == b.Variant && a.Readings.SequenceEqual(b.Readings));
    }

    [Theory]
    [InlineData("上\tREADING うえ")]                                   // CLASS が無い
    [InlineData("上\tCLASS NOUN")]                                     // READING が無い
    [InlineData("上\tCLASS NOUN\tCLASS NOUN\tREADING うえ")]
    [InlineData("上\tCLASS PLACE\tREADING うえ")]
    [InlineData("上\tCLASS NOUN\tREADING うえ\tREADING うえ RARE")]
    [InlineData("上\tCLASS NOUN\tREADING うえ COMMON")]
    [InlineData("上\tCLASS NOUN\tREADING うえ RARE RARE")]
    [InlineData("上\tCLASS NOUN\tGENRE IT\tREADING うえ")]
    [InlineData("上\tCLASS NOUN\t\tREADING うえ")]                     // 空の欄
    [InlineData("上\tCLASS NOUN\tREADING  うえ")]
    [InlineData("上\tCLASS NOUN\tREADING うえ ")]
    [InlineData("上\tCLASS NOUN\tVARIANT yes\tREADING うえ")]
    [InlineData("GitHub\tCLASS NOUN\tSPELLING GitHub\tREADING ぎっとはぶ")] // 綴りは小文字
    [InlineData("上\tCLASS NOUN\tREADING うえ\n上\tCLASS NOUN\tREADING かみ")] // 表記の重複
    public static void Parse_RejectsMalformedLine(string text)
    {
        var e = Assert.Throws<FormatException>(() => WordDictionary.Parse("test.txt", text));
        Assert.StartsWith("test.txt:", e.Message, StringComparison.Ordinal);
    }
}
