// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Libraries.Lexicon;

/// <summary>品詞と活用の種類。</summary>
internal enum WordClass
{
    Noun,
    ProperNoun,
    SuruNoun,
    VerbIchidan,
    VerbGodanK,
    VerbGodanG,
    VerbGodanS,
    VerbGodanT,
    VerbGodanN,
    VerbGodanB,
    VerbGodanM,
    VerbGodanR,
    VerbGodanW,
    VerbIku,
    VerbAru,
    VerbGozaru,
    VerbTou,
    VerbKuru,
    VerbSuru,
    AdjI,
    Interjection,
    Number,
    Symbol,
}

/// <summary>語の 1 つの読み。</summary>
internal sealed record WordReading(string Text, bool Shortened, bool Misspelled, bool Rare);

/// <summary>語の辞書の 1 行 (1 語)。</summary>
internal sealed record Word(string Surface, WordClass Class, string? Spelling, bool Variant, IReadOnlyList<WordReading> Readings);

/// <summary>
/// 語の辞書 (1 行に 1 語。<c>表記&lt;TAB&gt;CLASS 品詞&lt;TAB&gt;SPELLING 綴り&lt;TAB&gt;VARIANT&lt;TAB&gt;READING 読み [SHORTENED] [MISSPELLED] [RARE] …</c>)。
/// 読めない行は飛ばさずに例外にする。組み込みの辞書の形式の検査は、テストで全行を読むことで行う。
/// </summary>
internal static class WordDictionary
{
    /// <summary>この形式で書いた組み込みの辞書。</summary>
    public static IReadOnlyList<string> EmbeddedNames { get; } = ["brands.txt"];

    private static readonly Dictionary<string, Lazy<IReadOnlyList<Word>>> Embedded =
        EmbeddedNames.ToDictionary(name => name, name => new Lazy<IReadOnlyList<Word>>(() => Parse(name, DictionarySource.ReadEmbedded(name))));

    /// <summary>組み込みの辞書 name の語 (行の順)。</summary>
    public static IReadOnlyList<Word> ReadEmbedded(string name) => Embedded[name].Value;

    private static readonly Dictionary<string, WordClass> Classes = new(StringComparer.Ordinal)
    {
        ["NOUN"] = WordClass.Noun,
        ["PROPER_NOUN"] = WordClass.ProperNoun,
        ["SURU_NOUN"] = WordClass.SuruNoun,
        ["VERB_ICHIDAN"] = WordClass.VerbIchidan,
        ["VERB_GODAN_K"] = WordClass.VerbGodanK,
        ["VERB_GODAN_G"] = WordClass.VerbGodanG,
        ["VERB_GODAN_S"] = WordClass.VerbGodanS,
        ["VERB_GODAN_T"] = WordClass.VerbGodanT,
        ["VERB_GODAN_N"] = WordClass.VerbGodanN,
        ["VERB_GODAN_B"] = WordClass.VerbGodanB,
        ["VERB_GODAN_M"] = WordClass.VerbGodanM,
        ["VERB_GODAN_R"] = WordClass.VerbGodanR,
        ["VERB_GODAN_W"] = WordClass.VerbGodanW,
        ["VERB_IKU"] = WordClass.VerbIku,
        ["VERB_ARU"] = WordClass.VerbAru,
        ["VERB_GOZARU"] = WordClass.VerbGozaru,
        ["VERB_TOU"] = WordClass.VerbTou,
        ["VERB_KURU"] = WordClass.VerbKuru,
        ["VERB_SURU"] = WordClass.VerbSuru,
        ["ADJ_I"] = WordClass.AdjI,
        ["INTERJECTION"] = WordClass.Interjection,
        ["NUMBER"] = WordClass.Number,
        ["SYMBOL"] = WordClass.Symbol,
    };

    /// <summary>本文 text を読む。読めない行があれば、name と行番号を付けた <see cref="FormatException"/>。</summary>
    public static IReadOnlyList<Word> Parse(string name, string text)
    {
        var words = new List<Word>();
        var surfaces = new HashSet<string>(StringComparer.Ordinal);
        var lineNo = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNo++;
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith('#')) continue;
            try
            {
                var word = ParseLine(line);
                if (!surfaces.Add(word.Surface)) throw new FormatException($"表記「{word.Surface}」が重複している");
                words.Add(word);
            }
            catch (FormatException e)
            {
                throw new FormatException($"{name}:{lineNo}: {e.Message}", e);
            }
        }
        return words;
    }

    private static Word ParseLine(string line)
    {
        var fields = line.Split('\t');
        if (fields.Any(f => f.Length == 0 || f.Trim() != f)) throw new FormatException("空の欄か、前後に空白のある欄がある");
        WordClass? wordClass = null;
        string? spelling = null;
        var variant = false;
        var readings = new List<WordReading>();
        foreach (var field in fields.Skip(1))
        {
            var parts = field.Split(' ');
            if (parts.Any(p => p.Length == 0)) throw new FormatException($"「{field}」に連続した空白がある");
            switch (parts[0])
            {
                case "CLASS":
                    if (wordClass is not null) throw new FormatException("CLASS が 2 つある");
                    if (parts.Length != 2 || !Classes.TryGetValue(parts[1], out var parsed)) throw new FormatException($"「{field}」が知らない CLASS");
                    wordClass = parsed;
                    break;
                case "SPELLING":
                    if (spelling is not null) throw new FormatException("SPELLING が 2 つある");
                    spelling = field["SPELLING ".Length..];
                    // 打った英字は小文字にして引く
                    if (!spelling.All(c => c is >= ' ' and <= '~' and not (>= 'A' and <= 'Z'))) throw new FormatException($"SPELLING「{spelling}」が大文字を含まない ASCII でない");
                    break;
                case "VARIANT":
                    if (variant) throw new FormatException("VARIANT が 2 つある");
                    if (parts.Length != 1) throw new FormatException($"「{field}」: VARIANT は値を持たない");
                    variant = true;
                    break;
                case "READING":
                    if (parts.Length < 2) throw new FormatException("READING に読みが無い");
                    var reading = ParseReading(parts[1], parts[2..]);
                    if (readings.Any(r => r.Text == reading.Text)) throw new FormatException($"READING「{reading.Text}」が重複している");
                    readings.Add(reading);
                    break;
                default:
                    throw new FormatException($"「{parts[0]}」が知らないキー");
            }
        }
        if (wordClass is not { } resolved) throw new FormatException("CLASS が無い");
        if (readings.Count == 0) throw new FormatException("READING が無い");
        return new(fields[0], resolved, spelling, variant, readings);
    }

    private static WordReading ParseReading(string text, string[] flags)
    {
        if (flags.Distinct().Count() != flags.Length) throw new FormatException($"READING「{text}」のフラグが重複している");
        foreach (var flag in flags)
        {
            if (flag is not ("SHORTENED" or "MISSPELLED" or "RARE")) throw new FormatException($"「{flag}」が知らないフラグ");
        }
        return new(text, flags.Contains("SHORTENED"), flags.Contains("MISSPELLED"), flags.Contains("RARE"));
    }
}
