// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Libraries.Lexicon;

namespace Meltype.Tests;

public static class WordDictionaryTests
{
    // 語の辞書 (dictionaries/words/) と dictionaries/special/ の辞書。dictionaries/special/ の辞書も語の辞書の形式で書く
    private static IEnumerable<(string Name, IReadOnlyList<Word> Words)> Embedded() =>
        WordDictionary.EmbeddedNames.Select(name => (name, WordDictionary.ReadEmbedded(name)))
            .Concat(DictionarySource.EmbeddedNames(DictionarySource.Special).Select(name => ($"special/{name}", WordDictionary.ReadEmbedded(name, DictionarySource.Special))));

    [Fact]
    public static void EmbeddedDictionaries_AgreeOnTheSameWord()
    {
        // 読めない行と、ファイルの中の同じ語の重複は Parse が例外にする。ファイルをまたぐ同じ語は、語の性質が一致していなければならない
        var first = new Dictionary<(string, WordClass), (string Name, Word Word)>();
        var mismatches = new List<string>();
        foreach (var (name, words) in Embedded())
        {
            foreach (var word in words)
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
        var untypeable = Embedded()
            .SelectMany(d => d.Words.SelectMany(w => w.Readings.Where(r => !Typeable(r.Text)).Select(r => $"{d.Name}: {w.Surface} {r.Text}")));
        Assert.Empty(untypeable);
    }

    [Fact]
    public static void Dictionaries_HaveNoLostCharacters()
    {
        // 分野の辞書の元の辞書には、字が落ちて ? になった語がある (SKK-JISYO.fullname の 細川護??。参照: https://github.com/skk-dev/dict/issues/65)。作るスクリプトが捨てる
        var lost = Embedded()
            .SelectMany(d => d.Words.Where(w => w.Class != WordClass.Symbol && w.Surface.Contains('?')).Select(w => $"{d.Name}: {w.Surface}"));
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
    public static void DictionaryWords_ReachMozcThroughExactlyOnePath()
    {
        // 語の辞書の語は、make-meltype-dictionary.py が Mozc のデータに、UserDictionary が活用する語 (Conjugates) を Mozc のユーザー辞書に渡す。
        // CLASS ごとに 1 語書いた辞書をスクリプトに渡し、記号の CLASS はどちらにも渡らず、ほかの CLASS はどちらか一方だけに渡ることを確かめる。
        var names = WordDictionary.ClassNames.ToList();
        var toMozcData = WordsForMozc("general.txt", names.Select((name, i) => $"語{i}\tCLASS {name}\tREADING ご"))
            .Select(line => line.Split('\t')[2]).ToHashSet(StringComparer.Ordinal);
        var wrong = names.Where(name =>
        {
            var wordClass = WordDictionary.Parse("general.txt", $"語\tCLASS {name}\tREADING ご").Single().Class;
            var toUserDictionary = Dictionary.UserDictionary.Conjugates(wordClass);
            return wordClass == WordClass.Symbol ? toMozcData.Contains(name) || toUserDictionary : toMozcData.Contains(name) == toUserDictionary;
        });
        Assert.Empty(wrong);
    }

    [Fact]
    public static void ReachesMozcData_MatchesMakeMeltypeDictionary()
    {
        // 候補辞書は、RARE の読みのうち Mozc のデータに入らない読みだけを足す (CandidateDictionary)。make-meltype-dictionary.py と条件がずれると、
        // Mozc にも候補辞書にも無い読みができるか、候補辞書が Mozc の候補の順を変える
        string[] lines =
        [
            "名詞\tCLASS NOUN\tREADING めいし",
            "固有名詞\tCLASS PROPER_NOUN\tREADING こゆうめいし",
            "Union-Find\tCLASS NOUN\tSPELLING union-find\tREADING ゆにおんふぁいんど",
            "氣\tCLASS NOUN\tVARIANT\tREADING き",
            "上\tCLASS NOUN\tREADING うえ\tREADING かみ RARE",
            "競技プログラミング\tCLASS NOUN\tREADING きょうぷろ SHORTENED\tREADING きょうぎぷろぐらみんぐ",
            "価格\tCLASS NOUN\tREADING かがく MISSPELLED",
            "…\tCLASS SYMBOL\tREADING ...\tREADING てんてんてん",
            "墜とす\tCLASS VERB_GODAN_S\tREADING おとす",
            "ー＞\tCLASS NOUN\tREADING ー＞",
            "々\tCLASS NOUN\tREADING ゝ",
        ];
        var csharp = WordDictionary.Parse("test.txt", string.Join('\n', lines))
            .SelectMany(w => w.Readings.Where(r => WordDictionary.ReachesMozcData(w.Class, w.Surface, w.Variant, r.Text, r.Shortened, r.Misspelled))
                .Select(r => $"{r.Text}\t{w.Surface}"));
        var python = WordsForMozc("test.txt", lines).Select(line => string.Join('\t', line.Split('\t')[..2]));
        Assert.Equal(python.Order(StringComparer.Ordinal), csharp.Order(StringComparer.Ordinal));
    }

    /// <summary>make-meltype-dictionary.py の words_for_mozc に、語の辞書 name (lines) だけのフォルダーを渡した結果 (読み・表記・CLASS をタブで区切った行)。</summary>
    private static List<string> WordsForMozc(string name, IEnumerable<string> lines)
    {
        // Python は、Windows の CI (setup-python) では python、Linux・macOS では python3
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Meltype.sln"))) dir = Path.GetDirectoryName(dir);
        using var words = new TempDirectory();
        words.Write(name, string.Join('\n', lines));
        var start = new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsWindows() ? "python" : "python3")
        {
            ArgumentList =
            {
                "-c",
                "import importlib.util, pathlib, sys\n" +
                "sys.stdout.reconfigure(encoding='utf-8')\n" +
                "spec = importlib.util.spec_from_file_location('m', sys.argv[1]); m = importlib.util.module_from_spec(spec); spec.loader.exec_module(m)\n" +
                "print('\\n'.join(f'{r}\\t{s}\\t{c}' for r, s, c, _ in m.words_for_mozc(pathlib.Path(sys.argv[2]))))",
                Path.Combine(dir!, "native", "mozc", "make-meltype-dictionary.py"),
                words.Path,
            },
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
        };
        using var python = System.Diagnostics.Process.Start(start)!;
        var output = python.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        python.WaitForExit();
        Assert.Equal(0, python.ExitCode);
        return output;
    }

    [Fact]
    public static void SpelledWords_LeaveOutWordsWithOnlyRareReadings()
    {
        // 分野の辞書の英字の固有名詞 (domain-names.txt の ITOH・domain-propernouns.txt の TIS) は、日英の判定と英字の名前の予測に入れない
        Assert.DoesNotContain(WordDictionary.SpelledWords, w => w.Spelling is "itoh" or "tis");
        Assert.Contains(WordDictionary.SpelledWords, w => w.Spelling == "xiaomi");
        // 読みの無い語 (countries.txt の Afghanistan) は入れる
        Assert.Contains(WordDictionary.SpelledWords, w => w.Spelling == "afghanistan" && w.Readings.IsEmpty);
    }

    [Fact]
    public static void SpelledProperNouns_AgreeOnSurfaceAcrossDictionaries()
    {
        // ProperNouns は綴りで引いて表記を返すので、同じ綴りの固有名詞は辞書をまたいでも表記を 1 つにする (Gucci と GUCCI を両方書かない)
        var conflicts = WordDictionary.SpelledWords.Where(w => w.Class == WordClass.ProperNoun)
            .GroupBy(w => w.Spelling, StringComparer.Ordinal)
            .Where(g => g.Select(w => w.Surface).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(g => string.Join(" / ", g.Select(w => w.Surface).Distinct(StringComparer.Ordinal)));
        Assert.Empty(conflicts);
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
            "Louis Vuitton\tCLASS PROPER_NOUN\tSPELLING louis vuitton\tREADING るいゔぃとん",
            "Heroku\tCLASS PROPER_NOUN\tSPELLING heroku"));
        Assert.Equal(
            [
                new Word("#⃣", WordClass.Symbol, null, false, [new("しゃーぷ", false, false, false)]),
                new Word("ChatGPT", WordClass.Noun, "chatgpt", false, [new("ちゃっとじーぴーてぃー", false, false, false), new("ちゃっぴー", true, false, false)]),
                new Word("氣", WordClass.Noun, null, true, [new("き", false, false, false)]),
                new Word("上", WordClass.Noun, null, false, [new("うえ", false, false, false), new("かみ", false, false, true)]),
                new Word("Louis Vuitton", WordClass.ProperNoun, "louis vuitton", false, [new("るいゔぃとん", false, false, false)]),
                new Word("Heroku", WordClass.ProperNoun, "heroku", false, []),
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
    [InlineData("上\tCLASS NOUN")]                                     // READING も SPELLING も無い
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
