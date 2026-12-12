// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Libraries.Lexicon;

namespace Meltype.Tests;

public static class WordDictionaryTests
{
    [Fact]
    public static void EmbeddedDictionaries_AgreeOnTheSameWord()
    {
        // 読めない行と、ファイルの中の同じ語の重複は Parse が例外にする。ファイルをまたぐ同じ語は、語の性質が一致していなければならない
        var first = new Dictionary<(string, WordClass), (string Name, Word Word)>();
        var mismatches = new List<string>();
        foreach (var name in WordDictionary.EmbeddedNames)
        {
            foreach (var word in WordDictionary.ReadEmbedded(name))
            {
                if (!first.TryAdd((word.Surface, word.Class), (name, word)) && first[(word.Surface, word.Class)] is var (otherName, other) &&
                    (other.Spelling != word.Spelling || other.Variant != word.Variant))
                    mismatches.Add($"{word.Surface} ({otherName} と {name})");
            }
        }
        Assert.Empty(mismatches);
    }

    [Fact]
    public static void EmbeddedDictionaries_ReadingsCanBeTyped()
    {
        // 読みは打ったかなと完全一致で引くので、打って作れる文字列だけ: ひらがな、記号の読み (/ @ . ast)、
        // ローマ字入力で全角になる記号 (-> の読みは ー＞)。全角の英数字は打っても出てこない
        static bool Typeable(string reading) =>
            reading.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー' or 'ゔ' or '゛' or '゜') ||
            reading.All(c => c is > ' ' and <= '~') ||
            reading.All(c => c is 'ー' or (>= '！' and <= '／') or (>= '：' and <= '＠') or (>= '［' and <= '｀') or (>= '｛' and <= '～'));
        var untypeable = WordDictionary.EmbeddedNames
            .SelectMany(name => WordDictionary.ReadEmbedded(name).SelectMany(w => w.Readings.Where(r => !Typeable(r.Text)).Select(r => $"{name}: {w.Surface} {r.Text}")));
        Assert.Empty(untypeable);
    }

    [Fact]
    public static void DomainDictionaries_HaveNoLostCharacters()
    {
        // 分野の辞書の元の辞書には、字が落ちて ? になった語がある (SKK-JISYO.fullname の 細川護??。参照: https://github.com/skk-dev/dict/issues/65)。作るスクリプトが捨てる
        var lost = WordDictionary.EmbeddedNames.Where(name => name.StartsWith("domain-", StringComparison.Ordinal))
            .SelectMany(name => WordDictionary.ReadEmbedded(name).Where(w => w.Surface.Contains('?')).Select(w => $"{name}: {w.Surface}"));
        Assert.Empty(lost);
    }

    [Fact]
    public static void EveryWordClassHasMozcPos()
    {
        foreach (var wordClass in Enum.GetValues<WordClass>())
        {
            Assert.NotEmpty(Dictionary.UserDictionary.MozcPos(wordClass));
            _ = Dictionary.UserDictionary.Conjugates(wordClass);
        }
    }

    [Fact]
    public static void MozcDataClasses_AreTheClassesThatDoNotConjugate()
    {
        // Mozc のデータに渡す CLASS (make-meltype-dictionary.py の POS_OF_CLASS) と、Mozc のユーザー辞書に渡さない CLASS (UserDictionary.Conjugates) は、記号を除いて同じ。
        // 片方だけ直すと、その CLASS の mozc.txt の語はどちらにも渡らない
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Meltype.sln"))) dir = Path.GetDirectoryName(dir);
        var script = File.ReadAllText(Path.Combine(dir!, "native", "mozc", "make-meltype-dictionary.py"));
        var table = System.Text.RegularExpressions.Regex.Match(script, @"^POS_OF_CLASS = \{(.*?)^\}", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.Multiline).Groups[1].Value;
        var python = System.Text.RegularExpressions.Regex.Matches(table, @"""([A-Z_]+)"":")
            .Select(m => WordDictionary.Parse("POS_OF_CLASS", $"語\tCLASS {m.Groups[1].Value}\tREADING ご").Single().Class).Order();
        var csharp = Enum.GetValues<WordClass>().Where(c => c != WordClass.Symbol && !Dictionary.UserDictionary.Conjugates(c)).Order();
        Assert.Equal(string.Join(",", csharp), string.Join(",", python));
    }

    [Fact]
    public static void Parse_ReadsWordAndReadingFacts()
    {
        var words = WordDictionary.Parse("test.txt", string.Join('\n',
            "# コメント",
            "#",
            "",
            "#⃣\tCLASS SYMBOL\tREADING しゃーぷ",
            "ChatGPT\tCLASS NOUN\tSPELLING chatgpt\tREADING ちゃっとじーぴーてぃー\tREADING ちゃっぴー SHORTENED",
            "氣\tCLASS NOUN\tVARIANT\tREADING き",
            "上\tCLASS NOUN\tREADING うえ\tREADING かみ RARE\r",
            "Louis Vuitton\tCLASS PROPER_NOUN\tSPELLING louis vuitton\tREADING るいゔぃとん"));
        Assert.Equal(
            [
                new Word("#⃣", WordClass.Symbol, null, false, [new("しゃーぷ", false, false, false)]),
                new Word("ChatGPT", WordClass.Noun, "chatgpt", false, [new("ちゃっとじーぴーてぃー", false, false, false), new("ちゃっぴー", true, false, false)]),
                new Word("氣", WordClass.Noun, null, true, [new("き", false, false, false)]),
                new Word("上", WordClass.Noun, null, false, [new("うえ", false, false, false), new("かみ", false, false, true)]),
                new Word("Louis Vuitton", WordClass.ProperNoun, "louis vuitton", false, [new("るいゔぃとん", false, false, false)]),
            ],
            words,
            (a, b) => a.Surface == b.Surface && a.Class == b.Class && a.Spelling == b.Spelling && a.Variant == b.Variant && a.Readings.SequenceEqual(b.Readings));
    }

    [Fact]
    public static void Parse_KeepsSameSurfaceWithDifferentClass()
    {
        var words = WordDictionary.Parse("test.txt", "足\tCLASS NOUN\tREADING あし\n足\tCLASS PROPER_NOUN\tREADING たり");
        Assert.Equal([WordClass.Noun, WordClass.ProperNoun], words.Select(w => w.Class));
    }

    [Theory]
    [InlineData("上\tREADING うえ")]                                  // CLASS が無い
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
    [InlineData("上\tCLASS NOUN\tREADING うえ\n上\tCLASS NOUN\tREADING かみ")] // 同じ語の重複
    public static void Parse_RejectsMalformedLine(string text)
    {
        var e = Assert.Throws<FormatException>(() => WordDictionary.Parse("test.txt", text));
        Assert.StartsWith("test.txt:", e.Message, StringComparison.Ordinal);
    }
}
