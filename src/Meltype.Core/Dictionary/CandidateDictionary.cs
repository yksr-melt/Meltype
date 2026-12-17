// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using Meltype.Libraries.Lexicon;

namespace Meltype.Dictionary;

/// <summary>
/// 変換候補の補助辞書 (読み → 候補)。語の辞書の語 (分野の辞書は変換エンジンが出せない英字の語・略語・記号だけ) と絵文字を足す。
/// 組み込みの語の辞書 (dictionaries/words/) と、%LOCALAPPDATA%\Meltype\dictionaries\candidates.txt
/// (1 行に「読み 候補 候補 …」。# 以降はコメント) を読む。
/// 組み込み辞書はすべて読み取り専用の <see cref="PackedKeyTable"/> としてプロセスで一度だけ構築し、カタカナ表記は初回参照時に構築する。
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "日本語入力の辞書を表す既存の公開名。コレクション型を表すものではない。")]
internal sealed class CandidateDictionary
{
    private static readonly Lazy<BuiltInData> SharedBuiltIn = new(LoadBuiltIn);

    private readonly BuiltInData _builtIn;
    private readonly Dictionary<string, List<string>> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _emoji = new(StringComparer.Ordinal);

    public CandidateDictionary() : this(BuiltInData.Empty) { }

    private CandidateDictionary(BuiltInData builtIn) => _builtIn = builtIn;

    public int Count =>
        _builtIn.Count +
        _entries.Keys.Count(k => !_builtIn.Contains(k)) +
        _emoji.Keys.Count(k => !_builtIn.Contains(k) && !_entries.ContainsKey(k));

    public static CandidateDictionary Load(string? userDirectory)
    {
        var dictionary = new CandidateDictionary(SharedBuiltIn.Value);
        Config.DataFile.LoadUserText(userDirectory, "emoji.txt", "ユーザーの絵文字辞書", dictionary.AddTabText);
        Config.DataFile.LoadUserText(userDirectory, "candidates.txt", "ユーザーの候補辞書", dictionary.AddText);
        return dictionary;
    }

    private static BuiltInData LoadBuiltIn()
    {
        // 分野の辞書 (domain-*.txt) からは、Mozc が出せない語 (英字の語・SHORTENED の読み・記号・活用する語など) だけを足す。
        // ほかの語は Mozc のデータに渡し、Mozc の候補の順 (同じ読みの Mozc の語より後ろ) で出す (#1650)。
        // ほかの辞書からは、Mozc のデータに渡す語も足し、読み全体を 1 つの文節にまとめる (Contains)。Mozc は短い読みを分ける
        // (ななひ → 七 + ひ・さんじょう → 三 + じょう) ので、Mozc のデータにある語でも、読み全体の語 (七柊・惨状) は Mozc の候補に出ない。
        // 分野の辞書の読みは文節をまとめない: 読みが多く、ふだんの文 (えかく → 絵|描く) が駅名 (永覚) に合わさる
        var table = new System.Text.StringBuilder();
        var clauses = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in WordDictionary.EmbeddedNames)
        {
            if (name.StartsWith("emoji", StringComparison.Ordinal) || UserDictionary.EngineFixNames.Contains(name)) continue;
            var domain = name.StartsWith("domain-", StringComparison.Ordinal);
            WordDictionary.AppendReadingTable(name, table, mozcReadings: !domain);
            if (!domain) WordDictionary.AddReadings(name, clauses);
        }
        var entries = PackedKeyTable.FromTabText(table.ToString());
        // 絵文字・顔文字 (手で書いた emoji.txt の後に、Unicode CLDR から作った emoji-cldr.txt が並ぶ)
        table.Clear();
        foreach (var name in (string[])["emoji.txt", "emoji-cldr.txt"]) WordDictionary.AppendReadingTable(name, table, mozcReadings: true);
        var emoji = PackedKeyTable.FromTabText(table.ToString());
        // 英単語のカタカナ表記 (katakana-spellings.txt) は初回参照時に構築する
        var katakana = new Lazy<PackedKeyTable>(() =>
            PackedKeyTable.FromSpaceText(DictionarySource.ReadEmbedded("katakana-spellings.txt")));
        return new(entries, clauses.ToFrozenSet(StringComparer.Ordinal), emoji, katakana);
    }

    public void AddText(string text)
    {
        foreach (var (_, line) in DictionarySource.ScanLinesWithoutComments(text))
        {
            string? reading = null;
            List<string>? list = null;
            var i = 0;
            while (i < line.Length)
            {
                while (i < line.Length && DictionarySource.IsSpaceSeparator(line[i])) i++;
                var start = i;
                while (i < line.Length && !DictionarySource.IsSpaceSeparator(line[i])) i++;
                if (i == start) break;
                var token = line[start..i].ToString();
                if (reading is null) reading = token;
                else AddUnique(list ??= GetOrCreate(_entries, reading), token);
            }
        }
    }

    /// <summary>
    /// 絵文字・顔文字の辞書 (emoji.txt)。顔文字には空白や # が入るので、区切りはタブだけ、コメントは行頭の # だけ。
    /// </summary>
    public void AddTabText(string text)
    {
        foreach (var (_, line) in DictionarySource.ScanDataLines(text))
        {
            string? reading = null;
            List<string>? list = null;
            foreach (var range in line.Split('\t'))
            {
                var field = line[range].Trim();
                if (field.IsEmpty) continue;
                var token = field.ToString();
                if (reading is null) reading = token;
                else AddUnique(list ??= GetOrCreate(_emoji, reading), token);
            }
        }
    }

    /// <summary>
    /// 読みそのものが辞書 (絵文字を含む) にあるか (先頭一致ではなく)。読み全体を 1 つの文節にまとめるのに使う。
    /// </summary>
    public bool Contains(string reading) =>
        _builtIn.Clauses.Contains(reading) || _builtIn.Emoji.ContainsKey(reading) || _entries.ContainsKey(reading) || _emoji.ContainsKey(reading);

    public void Add(string reading, IEnumerable<string> words)
    {
        var list = GetOrCreate(_entries, reading);
        foreach (var word in words) AddUnique(list, word);
    }

    private static List<string> GetOrCreate(Dictionary<string, List<string>> entries, string reading)
    {
        if (!entries.TryGetValue(reading, out var list))
        {
            list = [];
            entries[reading] = list;
        }
        return list;
    }

    private static void AddUnique(List<string> list, string word)
    {
        if (!list.Contains(word)) list.Add(word);
    }

    /// <summary>
    /// 文節の読みに対する候補。文節は助詞などを含む (はしを) ので、辞書にある最長の先頭部分を置き換え、
    /// 残りはかなのまま付ける (箸を / 端を)。
    /// </summary>
    // 語の後ろに付いていてよい助詞・「だ」など
    private static readonly FrozenSet<string> Endings =
        ["", "を", "が", "は", "に", "で", "と", "も", "へ", "の", "や", "な", "だ", "です", "から", "まで", "より", "って", "とか", "さ", "ね", "よ"];

    /// <summary>候補 (同音異義語などの後ろに絵文字・顔文字)。</summary>
    public IReadOnlyList<string> Lookup(string reading) =>
        LookupWords(reading).Concat(LookupEmoji(reading)).Distinct().ToList();

    /// <summary>絵文字・顔文字以外の候補 (語の辞書の語とユーザーの candidates.txt の語)。</summary>
    public IReadOnlyList<string> LookupWords(string reading) => Lookup(_builtIn.Entries, _entries, reading);

    /// <summary>英単語 (小文字) のカタカナ表記 (export → エクスポート)。無ければ空。</summary>
    public IReadOnlyList<string> KatakanaSpellings(string word) => _builtIn.Katakana.Value.Lookup(word);

    /// <summary>絵文字・顔文字の候補 (手で書いた emoji.txt の順 → CLDR の順)。</summary>
    public IReadOnlyList<string> LookupEmoji(string reading) => Lookup(_builtIn.Emoji, _emoji, reading);

    private static List<string> Lookup(PackedKeyTable builtIn, Dictionary<string, List<string>>? extra, string reading)
    {
        for (var length = reading.Length; length >= 1; length--)
        {
            // 1 文字の読み (い → 位 胃 …) は、その読みだけの文節のときだけ (いきを → 位きを にしない)。
            if (length == 1 && reading.Length > 1) break;
            // 残りが助詞など (はし|を) のときだけ。語の途中 (ふく|ざつな → 服ざつな) では使わない。
            var rest = reading[length..];
            if (!Endings.Contains(rest)) continue;
            var keySpan = reading.AsSpan(0, length);
            var hasBuiltIn = builtIn.ContainsKey(keySpan);
            List<string>? extraWords = null;
            if (extra is { Count: > 0 }) extra.TryGetValue(length == reading.Length ? reading : reading[..length], out extraWords);
            if (!hasBuiltIn && extraWords is null) continue;

            var values = new List<string>();
            if (hasBuiltIn) builtIn.AppendValues(keySpan, values);
            if (extraWords is not null)
            {
                foreach (var word in extraWords) AddUnique(values, word);
            }
            if (rest.Length == 0) return values;
            for (var i = 0; i < values.Count; i++) values[i] += rest;
            return values;
        }
        return [];
    }

    private sealed class BuiltInData(PackedKeyTable entries, FrozenSet<string> clauses, PackedKeyTable emoji, Lazy<PackedKeyTable> katakana)
    {
        public static BuiltInData Empty { get; } = new(PackedKeyTable.Empty, FrozenSet<string>.Empty, PackedKeyTable.Empty, new(PackedKeyTable.Empty));

        public PackedKeyTable Entries { get; } = entries;
        public FrozenSet<string> Clauses { get; } = clauses;
        public PackedKeyTable Emoji { get; } = emoji;
        public Lazy<PackedKeyTable> Katakana { get; } = katakana;
        public int Count { get; } = entries.Count + emoji.CountKeysNotIn(entries);

        public bool Contains(ReadOnlySpan<char> reading) => Entries.ContainsKey(reading) || Emoji.ContainsKey(reading);
    }
}
