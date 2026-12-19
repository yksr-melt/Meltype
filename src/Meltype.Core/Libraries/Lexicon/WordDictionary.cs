// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Collections.Frozen;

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

/// <summary>英字の綴りのある語と、その RARE でない読み (<see cref="WordDictionary.SpelledWords"/>)。</summary>
internal sealed record SpelledWord(string Surface, string Spelling, WordClass Class, ImmutableArray<string> Readings);

/// <summary>語の辞書の 1 行 (1 語)。</summary>
internal sealed record Word(string Surface, WordClass Class, string? Spelling, bool Variant, IReadOnlyList<WordReading> Readings);

/// <summary>
/// 語の辞書 (1 行に 1 語。<c>表記&lt;TAB&gt;CLASS 品詞&lt;TAB&gt;SPELLING 綴り&lt;TAB&gt;VARIANT&lt;TAB&gt;READING 読み [SHORTENED] [MISSPELLED] [RARE] …</c>)。
/// READING と SPELLING のどちらかは要る。読みの無い語 (英語の固有名詞 Heroku) は、打った綴りだけで引く。
/// 読めない行は飛ばさずに例外にする。組み込みの辞書の形式の検査は、テストで全行を読むことで行う。
/// RARE はよく使う語でない読み (分野の辞書の語)。Mozc に渡す語は同じ読みの Mozc の語の後ろに出し (make-meltype-dictionary.py)、
/// 読みで文節をまとめず (<see cref="AppendReadingTable"/>)、日英の判定では重い語にする (<see cref="JudgingTexts"/>)。
/// 語は表記と CLASS の組で決まる (足: 名詞と人名)。辞書のファイルは出典ごとに分かれているので、同じ語が複数のファイルにあってよく、
/// その読みは合わせて使う。1 つのファイルの中では、同じ語は 1 行にまとめる。
/// RARE でない読みの語は、読み全体の候補で Mozc の候補より前に、辞書の名前の順・行の順で出る (候補辞書)。
/// Mozc が出せる語を先に出す読みは、その語も先に書く (おとす: 落とす・墜とす・堕とす)。
/// </summary>
internal static class WordDictionary
{
    /// <summary>この形式で書いた組み込みの辞書 (dictionaries/words/ のファイル)。名前の順。</summary>
    public static ImmutableArray<string> EmbeddedNames { get; } = [.. DictionarySource.EmbeddedNames(DictionarySource.Words)];

    /// <summary>
    /// Mozc・Zenzai が誤変換する語の辞書 (dictionaries/special/ のファイル)。変換では Mozc のユーザー辞書に渡し (UserDictionary)、
    /// 日英の判定では語の辞書と同じに使う (<see cref="JudgingTexts"/>)。
    /// 扱いはどのファイルも同じで、ファイルは語の意味で分けてある
    /// (cheap-zenzai-clone.txt: Mozc が知っているけど、スコアリングを間違える語。zenzai-guesses-wrong.txt: Mozc は正しく、Zenz が間違える語)。
    /// zenzai-guesses-wrong.txt は、Mozc のユーザー辞書の語の文節を Zenzai の答えで置き換えない (HybridConverter) ことで効く。
    /// </summary>
    public static ImmutableArray<string> EngineFixNames { get; } = ["cheap-zenzai-clone.txt", "zenzai-guesses-wrong.txt"];

    /// <summary>
    /// 組み込みの辞書 name (folder は <see cref="DictionarySource.Words"/> か <see cref="DictionarySource.Special"/>) の語 (行の順)。
    /// 読む側はそれぞれの索引を作るので、語の一覧は持ち続けず、呼ぶたびに読む (語の辞書は 6 万語あり、持ち続けると常駐のメモリが 20 MB ほど増える)。
    /// </summary>
    public static IReadOnlyList<Word> ReadEmbedded(string name, string folder = DictionarySource.Words) => Parse(name, DictionarySource.ReadEmbedded(name, folder));

    private static readonly FrozenDictionary<string, WordClass>.AlternateLookup<ReadOnlySpan<char>> ClassLookup = Classes().ToFrozenDictionary(StringComparer.Ordinal).GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>辞書に書く CLASS の名前すべて。</summary>
    internal static IEnumerable<string> ClassNames => ClassLookup.Dictionary.Keys;

    private static Dictionary<string, WordClass> Classes() => new(StringComparer.Ordinal)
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
        var keys = new HashSet<(string, WordClass)>();
        Scan(name, text, (line, facts, readings) =>
        {
            var word = ToWord(line, facts, readings);
            if (!keys.Add((word.Surface, word.Class))) throw new FormatException($"表記「{word.Surface}」で CLASS の同じ行が重複している");
            words.Add(word);
        });
        return words;
    }

    /// <summary>
    /// 語の辞書 (dictionaries/words/) の、CLASS が select に合う語 (辞書の名前の順・行の順)。
    /// 語の辞書は 6 万語あるので、合わない語の文字列やオブジェクトは作らない。
    /// </summary>
    public static List<Word> EmbeddedWordsOf(Func<WordClass, bool> select)
    {
        var words = new List<Word>();
        foreach (var name in EmbeddedNames)
        {
            Scan(name, DictionarySource.ReadEmbedded(name, DictionarySource.Words), (line, facts, readings) =>
            {
                if (select(facts.Class)) words.Add(ToWord(line, facts, readings));
            });
        }
        return words;
    }

    private static Word ToWord(ReadOnlySpan<char> line, LineFacts facts, List<ReadingRange> readings)
    {
        var wordReadings = new WordReading[readings.Count];
        for (var i = 0; i < readings.Count; i++)
        {
            var r = readings[i];
            wordReadings[i] = new(line[r.Text].ToString(), r.Shortened, r.Misspelled, r.Rare);
        }
        return new(line[facts.Surface].ToString(), facts.Class, facts.Spelling is { } spelling ? line[spelling].ToString() : null, facts.Variant, wordReadings);
    }

    /// <summary>
    /// 語の辞書の、英字の綴り (SPELLING) のある語と、その RARE でない読み。辞書の名前の順・行の順。一度だけ作る。
    /// 英字で打った語の大文字小文字と日英の判定 (ProperNouns)・日英の判定の読み (CommonReadings)・英字の名前の予測 (Predictor) に使う。
    /// 読みがどれも RARE の語 (分野の辞書の tis・itoh・医療の略語 IABP) は入れない。短い綴りや人名を英語と判定すると、日英の判定を誤る。
    /// 読みの無い語 (英語の固有名詞) は入れる。
    /// </summary>
    public static ImmutableArray<SpelledWord> SpelledWords => SharedSpelledWords.Value;

    private static readonly Lazy<ImmutableArray<SpelledWord>> SharedSpelledWords = new(() =>
    {
        var words = ImmutableArray.CreateBuilder<SpelledWord>();
        foreach (var name in EmbeddedNames)
        {
            Scan(name, DictionarySource.ReadEmbedded(name, DictionarySource.Words), (line, facts, readings) =>
            {
                if (facts.Spelling is not { } spelling) return;
                var texts = ImmutableArray.CreateBuilder<string>();
                foreach (var reading in readings)
                {
                    if (!reading.Rare) texts.Add(line[reading.Text].ToString());
                }
                if (readings.Count == 0 || texts.Count > 0) words.Add(new(line[facts.Surface].ToString(), line[spelling].ToString(), facts.Class, texts.ToImmutable()));
            });
        }
        return words.ToImmutable();
    });

    /// <summary>
    /// 組み込みの辞書 name (folder は <see cref="ReadEmbedded"/> と同じ) の「読み → 表記」を、「読み&lt;TAB&gt;表記」の行にして table に足す (<see cref="PackedKeyTable.FromTabText"/> に渡す)。
    /// RARE の読みは、Mozc のデータに入る読み (<see cref="ReachesMozcData"/>) なら足さない (Mozc の候補の順で出す)。
    /// RARE でない読みは wholeReadings にも足す (読み全体を 1 つの文節にまとめる読み)。
    /// 語の辞書は 6 万語あるので、語ごとの文字列やオブジェクトを作らない。同じ語の重複は見ない (組み込みの辞書はテストの <see cref="Parse"/> で見る)。
    /// </summary>
    public static void AppendReadingTable(string name, string folder, System.Text.StringBuilder table, HashSet<string> wholeReadings)
    {
        Scan(name, DictionarySource.ReadEmbedded(name, folder), (line, facts, readings) =>
        {
            var surface = line[facts.Surface];
            foreach (var reading in readings)
            {
                var text = line[reading.Text];
                if (!reading.Rare) wholeReadings.Add(text.ToString());
                else if (ReachesMozcData(facts.Class, surface, facts.Variant, text, reading.Shortened, reading.Misspelled)) continue;
                table.Append(text).Append('\t').Append(surface).Append('\n');
            }
        });
    }

    /// <summary>
    /// native/mozc/make-meltype-dictionary.py が Mozc のデータ (mozc.data) に入れる読みか (words_for_mozc と同じ条件)。
    /// 入れるのは、活用しない日本語の語の読み。英字の語・VARIANT と SHORTENED と MISSPELLED の読み・記号は、
    /// かなで打っても最初の候補にしないので入れない。
    /// </summary>
    internal static bool ReachesMozcData(WordClass wordClass, ReadOnlySpan<char> surface, bool variant, ReadOnlySpan<char> reading, bool shortened, bool misspelled) =>
        wordClass is WordClass.Noun or WordClass.ProperNoun or WordClass.SuruNoun or WordClass.Number or WordClass.Interjection &&
        !variant && !surface.ContainsAny(AsciiLetters) && !shortened && !misspelled &&
        !reading.IsEmpty && !reading.ContainsAnyExcept(MozcHiragana);

    private static readonly System.Buffers.SearchValues<char> LowerLetters = System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyz");
    private static readonly System.Buffers.SearchValues<char> AsciiLetters = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz");
    private static readonly System.Buffers.SearchValues<char> Hiragana = System.Buffers.SearchValues.Create("ぁあぃいぅうぇえぉおかがきぎくぐけげこごさざしじすずせぜそぞただちぢっつづてでとどなにぬねのはばぱひびぴふぶぷへべぺほぼぽまみむめもゃやゅゆょよらりるれろゎわゐゑをんゔゕゖー");
    // make-meltype-dictionary.py の HIRAGANA ([ぁ-ゖゝゞー])
    private static readonly System.Buffers.SearchValues<char> MozcHiragana = System.Buffers.SearchValues.Create("ぁあぃいぅうぇえぉおかがきぎくぐけげこごさざしじすずせぜそぞただちぢっつづてでとどなにぬねのはばぱひびぴふぶぷへべぺほぼぽまみむめもゃやゅゆょよらりるれろゎわゐゑをんゔゕゖゝゞー");

    /// <summary>
    /// 日英の判定に使う、語の辞書と <see cref="EngineFixNames"/> の語 (一度だけ作る。辞書は 12 万行あり、日英の判定は本文を 5 か所で読む)。
    /// Common と Rare は日本語の語の読みの「読み&lt;TAB&gt;活用の種類」の行 (readings.txt の形)、Spellings は英字の綴りの行 (english-words.txt の形)。どれも先頭に改行を付ける。
    /// <list type="bullet">
    /// <item>RARE の読みは Rare (readings-rare.txt と同じ重い日本語の語) にする。分野の辞書 (人名・駅名など 6 万語) を Common にすると、英単語を日本語と読む (she → しぇ・babe → ばべ)</item>
    /// <item>絵文字の辞書 (dictionaries/special/emoji*.txt) の読み (あおいはーと) は打つ語でないので入れない (omen → おめん・pain → ぱいん になる)。英字の表記の語の読みとひらがなでない読みも入れない</item>
    /// <item>綴りは英小文字だけで 5 文字以上。4 文字以下には、ローマ字として読める綴り (mino・nisa: 日本人名を minoせき にする) と頭字語 (ip・hd・min: minnani を minなに にする) が多い</item>
    /// <item>読みの無い語 (国名・英語の固有名詞) の綴りは入れない。日英の判定には ProperNouns が使い、ローマ字として最後まで読める綴り (marino・samoa) はそこで外している (#1869 のワークアラウンド)。ここに入れると marinochan が marinoちゃん になる</item>
    /// </list>
    /// </summary>
    public static (string Common, string Rare, string Spellings) JudgingTexts => SharedJudgingTexts.Value;

    private static readonly Lazy<(string Common, string Rare, string Spellings)> SharedJudgingTexts = new(() =>
    {
        var common = new System.Text.StringBuilder("\n");
        var rare = new System.Text.StringBuilder("\n");
        var spellings = new System.Text.StringBuilder("\n");
        foreach (var (name, folder) in EmbeddedNames.Select(n => (n, DictionarySource.Words)).Concat(EngineFixNames.Select(n => (n, DictionarySource.Special))))
        {
            Scan(name, DictionarySource.ReadEmbedded(name, folder), (line, facts, readings) =>
            {
                if (readings.Count > 0 && facts.Spelling is { } range && line[range] is { Length: >= 5 } spelling && !spelling.ContainsAnyExcept(LowerLetters)) spellings.Append(spelling).Append('\n');
                if (line[facts.Surface].ContainsAny(AsciiLetters)) return;
                var kind = ConjugationKind(facts.Class);
                foreach (var reading in readings)
                {
                    var text = line[reading.Text];
                    if (!text.ContainsAnyExcept(Hiragana)) (reading.Rare ? rare : common).Append(text).Append('\t').Append(kind).Append('\n');
                }
            });
        }
        return (common.ToString(), rare.ToString(), spellings.ToString());
    });

    /// <summary>readings.txt の活用の種類 (JMdict の品詞の記号)。活用しない語は空。</summary>
    private static string ConjugationKind(WordClass wordClass) => wordClass switch
    {
        WordClass.VerbIchidan => "v1",
        WordClass.VerbGodanK => "v5k",
        WordClass.VerbGodanG => "v5g",
        WordClass.VerbGodanS => "v5s",
        WordClass.VerbGodanT => "v5t",
        WordClass.VerbGodanN => "v5n",
        WordClass.VerbGodanB => "v5b",
        WordClass.VerbGodanM => "v5m",
        WordClass.VerbGodanR => "v5r",
        WordClass.VerbGodanW => "v5u",
        WordClass.VerbIku => "v5k-s",
        WordClass.VerbAru => "v5r-i",
        WordClass.VerbGozaru => "v5aru",
        WordClass.VerbTou => "v5u-s",
        WordClass.VerbKuru => "vk",
        WordClass.VerbSuru => "vs",
        WordClass.AdjI => "i",
        WordClass.Noun or WordClass.ProperNoun or WordClass.SuruNoun or WordClass.Interjection or WordClass.Number or WordClass.Symbol => "",
        _ => throw new ArgumentOutOfRangeException(nameof(wordClass), wordClass, null),
    };

    /// <summary>1 行の語の性質 (位置は行の中)。</summary>
    private readonly record struct LineFacts(Range Surface, WordClass Class, Range? Spelling, bool Variant);

    /// <summary>1 行の読み (位置は行の中)。</summary>
    private readonly record struct ReadingRange(Range Text, bool Shortened, bool Misspelled, bool Rare);

    private delegate void LineAction(ReadOnlySpan<char> line, LineFacts facts, List<ReadingRange> readings);

    private static void Scan(string name, string text, LineAction action)
    {
        var readings = new List<ReadingRange>(4);
        var lineNo = 0;
        foreach (var range in text.AsSpan().Split('\n'))
        {
            lineNo++;
            var line = text.AsSpan(range).TrimEnd('\r');
            // 表記が # で始まる語 (#⃣) があるので、コメントは # だけの行と「# 」で始まる行
            if (line is "" or "#" || line.StartsWith("# ", StringComparison.Ordinal)) continue;
            try
            {
                readings.Clear();
                action(line, ParseLine(line, readings), readings);
            }
            catch (FormatException e)
            {
                throw new FormatException($"{name}:{lineNo}: {e.Message}", e);
            }
        }
    }

    private static LineFacts ParseLine(ReadOnlySpan<char> line, List<ReadingRange> readings)
    {
        Range? surface = null;
        WordClass? wordClass = null;
        Range? spelling = null;
        var variant = false;
        foreach (var fieldRange in line.Split('\t'))
        {
            var field = line[fieldRange];
            if (field.IsEmpty || char.IsWhiteSpace(field[0]) || char.IsWhiteSpace(field[^1])) throw new FormatException("空の欄か、前後に空白のある欄がある");
            if (surface is null)
            {
                surface = fieldRange;
                continue;
            }
            if (field.Contains("  ", StringComparison.Ordinal)) throw new FormatException($"「{field}」に連続した空白がある");
            var start = fieldRange.Start.GetOffset(line.Length);
            var space = field.IndexOf(' ');
            var key = space < 0 ? field : field[..space];
            var value = space < 0 ? [] : field[(space + 1)..];
            var valueRange = space < 0 ? default : (start + space + 1)..fieldRange.End.GetOffset(line.Length);
            switch (key)
            {
                case "CLASS":
                    if (wordClass is not null) throw new FormatException("CLASS が 2 つある");
                    if (!ClassLookup.TryGetValue(value, out var parsed)) throw new FormatException($"「{field}」が知らない CLASS");
                    wordClass = parsed;
                    break;
                case "SPELLING":
                    if (spelling is not null) throw new FormatException("SPELLING が 2 つある");
                    if (!IsSpelling(value)) throw new FormatException($"SPELLING「{value}」が大文字を含まない ASCII でない");
                    spelling = valueRange;
                    break;
                case "VARIANT":
                    if (variant) throw new FormatException("VARIANT が 2 つある");
                    if (space >= 0) throw new FormatException($"「{field}」: VARIANT は値を持たない");
                    variant = true;
                    break;
                case "READING":
                    AddReading(line, valueRange, readings);
                    break;
                default:
                    throw new FormatException($"「{key}」が知らないキー");
            }
        }
        if (wordClass is not { } resolved) throw new FormatException("CLASS が無い");
        if (readings.Count == 0 && spelling is null) throw new FormatException("READING も SPELLING も無い");
        return new(surface!.Value, resolved, spelling, variant);
    }

    /// <summary>打った英字は小文字にして引くので、綴りは大文字を含まない ASCII。</summary>
    private static bool IsSpelling(ReadOnlySpan<char> value) =>
        !value.IsEmpty && !value.ContainsAnyExceptInRange(' ', '~') && !value.ContainsAnyInRange('A', 'Z');

    /// <summary>READING の欄 (行の中の valueRange) を readings に足す。</summary>
    private static void AddReading(ReadOnlySpan<char> line, Range valueRange, List<ReadingRange> readings)
    {
        if (line[valueRange].IsEmpty) throw new FormatException("READING に読みが無い");
        var reading = ParseReading(line, valueRange);
        foreach (var other in readings)
        {
            if (line[other.Text].SequenceEqual(line[reading.Text])) throw new FormatException($"READING「{line[reading.Text]}」が重複している");
        }
        readings.Add(reading);
    }

    /// <summary>「読み [フラグ …]」(行の中の valueRange)。</summary>
    private static ReadingRange ParseReading(ReadOnlySpan<char> line, Range valueRange)
    {
        var value = line[valueRange];
        var start = valueRange.Start.GetOffset(line.Length);
        Range? text = null;
        bool shortened = false, misspelled = false, rare = false;
        foreach (var partRange in value.Split(' '))
        {
            var part = value[partRange];
            if (text is null)
            {
                text = (start + partRange.Start.GetOffset(value.Length))..(start + partRange.End.GetOffset(value.Length));
                continue;
            }
            var duplicate = part switch
            {
                "SHORTENED" => shortened,
                "MISSPELLED" => misspelled,
                "RARE" => rare,
                _ => throw new FormatException($"「{part}」が知らないフラグ"),
            };
            if (duplicate) throw new FormatException($"READING「{line[text.Value]}」のフラグが重複している");
            shortened |= part is "SHORTENED";
            misspelled |= part is "MISSPELLED";
            rare |= part is "RARE";
        }
        return new(text!.Value, shortened, misspelled, rare);
    }
}
