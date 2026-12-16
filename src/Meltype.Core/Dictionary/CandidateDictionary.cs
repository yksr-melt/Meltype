// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using Meltype.Libraries.Lexicon;

namespace Meltype.Dictionary;

/// <summary>
/// 変換候補の補助辞書 (読み → 候補)。変換エンジンの候補に無い語と、候補の 10 番目より後ろにしか無い同音異義語 (とうてん → 当店/読点) を足す。
/// 組み込みの語の辞書 (dictionaries/words/candidates.txt など) と、%LOCALAPPDATA%\Meltype\dictionaries\candidates.txt
/// (1 行に「読み 候補 候補 …」。# 以降はコメント) を読む。
/// 組み込み辞書はすべて読み取り専用の <see cref="PackedKeyTable"/> としてプロセスで一度だけ構築し、分野辞書・カタカナ表記は初回参照時に構築する。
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
        // 英字で書く語 (loanwords.txt: リナックス → Linux) と社名・サービス名 (brands.txt: しゃおみ → Xiaomi) も同じ表にまとめる
        var entries = ByReading("candidates.txt", "loanwords.txt", "brands.txt");
        // 絵文字・顔文字 (手で書いた emoji.txt の後に、Unicode CLDR から作った emoji-cldr.txt が並ぶ)
        var emoji = ByReading("emoji.txt", "emoji-cldr.txt");
        // 分野の辞書 (domain-*.txt) と英単語のカタカナ表記 (katakana-spellings.txt) は初回参照時に構築する
        var domain = new Lazy<PackedKeyTable>(() => ByReading([.. WordDictionary.EmbeddedNames.Where(n => n.StartsWith("domain-", StringComparison.Ordinal))]));
        var katakana = new Lazy<PackedKeyTable>(() =>
            PackedKeyTable.FromSpaceText(DictionarySource.ReadEmbedded("katakana-spellings.txt")));
        return new(entries, emoji, domain, katakana);
    }

    /// <summary>語の辞書の「読み → 表記」の表。同じ読みの表記は、辞書の順・行の順に並ぶ。</summary>
    private static PackedKeyTable ByReading(params string[] names)
    {
        var table = new System.Text.StringBuilder();
        foreach (var name in names) WordDictionary.AppendReadingTable(name, table);
        return PackedKeyTable.FromTabText(table.ToString());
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
    /// 分野の辞書は含めない。読みが多いので、ふだんの文 (えかく → 絵|描く) が駅名 (永覚) に合わさって 1 つの文節になってしまう。
    /// </summary>
    public bool Contains(string reading) =>
        _builtIn.Contains(reading) || _entries.ContainsKey(reading) || _emoji.ContainsKey(reading);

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

    /// <summary>絵文字・顔文字以外の候補 (同音異義語・英字で書く語・社名)。</summary>
    public IReadOnlyList<string> LookupWords(string reading) => Lookup(_builtIn.Entries, _entries, reading);

    /// <summary>分野の辞書の候補 (病名・駅名・人名など)。</summary>
    public IReadOnlyList<string> LookupDomain(string reading) => Lookup(_builtIn.Domain.Value, null, reading);

    /// <summary>英単語 (小文字) のカタカナ表記 (export → エクスポート)。無ければ空。</summary>
    public IReadOnlyList<string> KatakanaSpellings(string word) => _builtIn.Katakana.Value.Lookup(word);

    /// <summary>絵文字・顔文字の候補 (手で書いた emoji.txt の順 → CLDR の順)。</summary>
    public IReadOnlyList<string> LookupEmoji(string reading) => Lookup(_builtIn.Emoji, _emoji, reading);

    /// <summary>文節をまたぐ候補には、助詞などを補わず読み全体が一致した語だけを使う。</summary>
    internal IReadOnlyList<string> LookupExactDomain(string reading) => _builtIn.Domain.Value.Lookup(reading);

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

    private sealed class BuiltInData(PackedKeyTable entries, PackedKeyTable emoji, Lazy<PackedKeyTable> domain, Lazy<PackedKeyTable> katakana)
    {
        public static BuiltInData Empty { get; } = new(PackedKeyTable.Empty, PackedKeyTable.Empty, new(PackedKeyTable.Empty), new(PackedKeyTable.Empty));

        public PackedKeyTable Entries { get; } = entries;
        public PackedKeyTable Emoji { get; } = emoji;
        public Lazy<PackedKeyTable> Domain { get; } = domain;
        public Lazy<PackedKeyTable> Katakana { get; } = katakana;
        public int Count { get; } = entries.Count + emoji.CountKeysNotIn(entries);

        public bool Contains(ReadOnlySpan<char> reading) => Entries.ContainsKey(reading) || Emoji.ContainsKey(reading);
    }
}
