// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Libraries.Lexicon;

namespace Meltype.Dictionary;

/// <summary>
/// 変換候補の補助辞書 (読み → 候補)。変換エンジンの候補に無い同音異義語 (はし → 橋/箸/端、とうてん → 当店/読点) を足す。
/// 形式は 1 行に「読み 候補 候補 …」。# 以降はコメント。
/// 組み込みの dictionaries/candidates.txt と %LOCALAPPDATA%\Meltype\dictionaries\candidates.txt を読む。
/// 組み込み辞書はプロセスで一度だけ読み込み、分野辞書・カタカナ表記はパック構造で初回参照時に構築する。
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "日本語入力の辞書を表す既存の公開名。コレクション型を表すものではない。")]
internal sealed class CandidateDictionary
{
    private static readonly Lazy<BuiltInData> SharedBuiltIn = new(LoadBuiltIn);

    private readonly BuiltInData? _builtIn;
    private readonly Dictionary<string, List<string>> _entries = new(StringComparer.Ordinal);

    // 絵文字・顔文字 (emoji.txt・emoji-cldr.txt)。変換の候補では最後にまとめて出すので、ほかの候補と分けて持つ。
    private readonly Dictionary<string, List<string>> _emoji = new(StringComparer.Ordinal);

    // 分野の辞書 (dictionaries/domain-*.txt。医療・駅名・人名など)。ふだん使わない人には誤った候補になりうるので、
    // ほかの候補と分けて持ち、ひらがな・カタカナの後ろに並べる (#1650)。
    private readonly Dictionary<string, List<string>> _domain = new(StringComparer.Ordinal);

    // 英単語のカタカナ表記 (dictionaries/katakana-spellings.txt。export → エクスポート)。英単語で引くので、読みで引くほかの候補と分けて持つ。
    private readonly Dictionary<string, List<string>> _katakana = new(StringComparer.Ordinal);

    public CandidateDictionary() { }

    private CandidateDictionary(BuiltInData builtIn) => _builtIn = builtIn;

    public int Count
    {
        get
        {
            if (_builtIn is null)
                return _entries.Count + _emoji.Keys.Count(k => !_entries.ContainsKey(k));
            var keys = new HashSet<string>(_builtIn.Entries.Keys, StringComparer.Ordinal);
            keys.UnionWith(_entries.Keys);
            keys.UnionWith(_builtIn.Emoji.Keys);
            keys.UnionWith(_emoji.Keys);
            return keys.Count;
        }
    }

    public static CandidateDictionary Load(string? userDirectory)
    {
        var dictionary = new CandidateDictionary(SharedBuiltIn.Value);
        Config.DataFile.LoadUserText(userDirectory, "emoji.txt", "ユーザーの絵文字辞書", dictionary.AddTabText);
        Config.DataFile.LoadUserText(userDirectory, "candidates.txt", "ユーザーの候補辞書", dictionary.AddText);
        return dictionary;
    }

    private static BuiltInData LoadBuiltIn()
    {
        var entries = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var emoji = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        AddSpaceText(entries, DictionarySource.ReadEmbedded("candidates.txt"));
        AddTabText(emoji, DictionarySource.ReadEmbedded("emoji.txt"));
        // Unicode CLDR の日本語の名前・キーワードから作った絵文字 (手で書いた emoji.txt の後に並ぶ)
        AddTabText(emoji, DictionarySource.ReadEmbedded("emoji-cldr.txt"));
        // 英字で書く語 (リナックス → Linux)。JMdict から作ったもの
        AddSpaceText(entries, DictionarySource.ReadEmbedded("loanwords.txt"));
        // JMdict に無い社名・サービス名 (しゃおみ → Xiaomi)。手で書いたもの
        AddSpaceText(entries, DictionarySource.ReadEmbedded("brands.txt"));
        var domain = new Lazy<PackedKeyTable>(() =>
            PackedKeyTable.FromTabText(string.Join('\n', DictionarySource.EmbeddedNames("domain-").Select(DictionarySource.ReadEmbedded))));
        var katakana = new Lazy<PackedKeyTable>(() =>
            PackedKeyTable.FromSpaceText(DictionarySource.ReadEmbedded("katakana-spellings.txt")));
        return new(entries, emoji, domain, katakana);
    }

    public void AddText(string text) => AddSpaceText(_entries, text);

    /// <summary>
    /// 絵文字・顔文字の辞書 (emoji.txt)。顔文字には空白や # が入るので、区切りはタブだけ、コメントは行頭の # だけ。
    /// </summary>
    public void AddTabText(string text) => AddTabText(_emoji, text);

    /// <summary>分野の辞書 (domain-*.txt)。形式は「読み<Tab>表記<Tab>表記 …」、行頭が # の行はコメント。</summary>
    public void AddDomainText(string text) => AddDomainText(_domain, text);

    private static void AddSpaceText(Dictionary<string, List<string>> target, string text)
    {
        for (var at = 0; at < text.Length;)
        {
            var end = text.IndexOf('\n', at);
            if (end < 0) end = text.Length;
            var line = text.AsSpan(at, end - at);
            at = end + 1;
            var hash = line.IndexOf('#');
            if (hash >= 0) line = line[..hash];
            AddSplit(target, line, static c => c is ' ' or '\t' or '\r' or '　');
        }
    }

    private static void AddTabText(Dictionary<string, List<string>> target, string text)
    {
        for (var at = 0; at < text.Length;)
        {
            var end = text.IndexOf('\n', at);
            if (end < 0) end = text.Length;
            var line = text.AsSpan(at, end - at).TrimEnd('\r');
            at = end + 1;
            if (line.TrimStart().StartsWith("#")) continue;
            AddTabFields(target, line, trimFields: true);
        }
    }

    private static void AddDomainText(Dictionary<string, List<string>> target, string text)
    {
        for (var at = 0; at < text.Length;)
        {
            var end = text.IndexOf('\n', at);
            if (end < 0) end = text.Length;
            var line = text.AsSpan(at, end - at).TrimEnd('\r');
            at = end + 1;
            if (line.Length == 0 || line[0] == '#') continue;
            AddTabFields(target, line, trimFields: false);
        }
    }

    private static void AddSplit(Dictionary<string, List<string>> target, ReadOnlySpan<char> line, Func<char, bool> isSeparator)
    {
        string? reading = null;
        List<string>? list = null;
        var i = 0;
        while (i < line.Length)
        {
            while (i < line.Length && isSeparator(line[i])) i++;
            var start = i;
            while (i < line.Length && !isSeparator(line[i])) i++;
            if (i == start) break;
            var token = line[start..i];
            if (reading is null)
            {
                reading = token.ToString();
            }
            else
            {
                list ??= GetOrCreate(target, reading);
                AddUnique(list, token.ToString());
            }
        }
    }

    private static void AddTabFields(Dictionary<string, List<string>> target, ReadOnlySpan<char> line, bool trimFields)
    {
        string? reading = null;
        List<string>? list = null;
        var i = 0;
        while (i < line.Length)
        {
            var tab = line[i..].IndexOf('\t');
            var field = tab >= 0 ? line.Slice(i, tab) : line[i..];
            i = tab >= 0 ? i + tab + 1 : line.Length;
            if (trimFields) field = field.Trim();
            if (field.Length == 0) continue;
            if (reading is null)
            {
                reading = field.ToString();
            }
            else
            {
                list ??= GetOrCreate(target, reading);
                AddUnique(list, field.ToString());
            }
        }
    }

    /// <summary>
    /// 読みそのものが辞書 (絵文字を含む) にあるか (先頭一致ではなく)。読み全体を 1 つの文節にまとめるのに使う。
    /// 分野の辞書は含めない。読みが多いので、ふだんの文 (えかく → 絵|描く) が駅名 (永覚) に合わさって 1 つの文節になってしまう。
    /// </summary>
    public bool Contains(string reading) =>
        _entries.ContainsKey(reading) || _emoji.ContainsKey(reading) ||
        _builtIn is { } b && (b.Entries.ContainsKey(reading) || b.Emoji.ContainsKey(reading));

    public void Add(string reading, IEnumerable<string> words) => Add(_entries, reading, words);

    private static void Add(Dictionary<string, List<string>> entries, string reading, IEnumerable<string> words)
    {
        var list = GetOrCreate(entries, reading);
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
    private static readonly HashSet<string> Endings =
        ["", "を", "が", "は", "に", "で", "と", "も", "へ", "の", "や", "な", "だ", "です", "から", "まで", "より", "って", "とか", "さ", "ね", "よ"];

    /// <summary>候補 (同音異義語などの後ろに絵文字・顔文字)。</summary>
    public IReadOnlyList<string> Lookup(string reading) =>
        LookupWords(reading).Concat(LookupEmoji(reading)).Distinct().ToList();

    /// <summary>絵文字・顔文字以外の候補 (同音異義語・英字で書く語・社名)。</summary>
    public IReadOnlyList<string> LookupWords(string reading) => Lookup(_builtIn?.Entries, _entries, reading);

    /// <summary>分野の辞書の候補 (病名・駅名・人名など)。</summary>
    public IReadOnlyList<string> LookupDomain(string reading) => LookupPacked(_builtIn?.Domain.Value, _domain, reading);

    /// <summary>英単語 (小文字) のカタカナ表記 (export → エクスポート)。無ければ空。</summary>
    public IReadOnlyList<string> KatakanaSpellings(string word)
    {
        var result = new List<string>();
        if (_builtIn is { } b) b.Katakana.Value.AppendValues(word.AsSpan(), result);
        if (_katakana.TryGetValue(word, out var extra))
            foreach (var item in extra) AddUnique(result, item);
        return result;
    }

    /// <summary>絵文字・顔文字の候補 (手で書いた emoji.txt の順 → CLDR の順)。</summary>
    public IReadOnlyList<string> LookupEmoji(string reading) => Lookup(_builtIn?.Emoji, _emoji, reading);

    private static List<string> Lookup(Dictionary<string, List<string>>? builtIn, Dictionary<string, List<string>> extra, string reading)
    {
        for (var length = reading.Length; length >= 1; length--)
        {
            // 1 文字の読み (い → 位 胃 …) は、その読みだけの文節のときだけ (いきを → 位きを にしない)。
            if (length == 1 && reading.Length > 1) break;
            // 残りが助詞など (はし|を) のときだけ。語の途中 (ふく|ざつな → 服ざつな) では使わない。
            var rest = reading[length..];
            if (!Endings.Contains(rest)) continue;
            var key = length == reading.Length ? reading : reading[..length];
            List<string>? baseWords = null;
            builtIn?.TryGetValue(key, out baseWords);
            extra.TryGetValue(key, out var extraWords);
            if (baseWords is null && extraWords is null) continue;
            var result = new List<string>((baseWords?.Count ?? 0) + (extraWords?.Count ?? 0));
            if (baseWords is not null)
                foreach (var w in baseWords) result.Add(w + rest);
            if (extraWords is not null)
                foreach (var w in extraWords)
                {
                    var candidate = w + rest;
                    if (!result.Contains(candidate)) result.Add(candidate);
                }
            return result;
        }
        return [];
    }

    private static List<string> LookupPacked(PackedKeyTable? packed, Dictionary<string, List<string>> extra, string reading)
    {
        for (var length = reading.Length; length >= 1; length--)
        {
            if (length == 1 && reading.Length > 1) break;
            var rest = reading[length..];
            if (!Endings.Contains(rest)) continue;
            var keySpan = reading.AsSpan(0, length);
            var hasPacked = packed is not null && packed.ContainsKey(keySpan);
            List<string>? extraWords = null;
            if (extra.Count > 0) extra.TryGetValue(length == reading.Length ? reading : reading[..length], out extraWords);
            if (!hasPacked && extraWords is null) continue;
            var values = new List<string>();
            if (hasPacked) packed!.AppendValues(keySpan, values);
            if (extraWords is not null)
                foreach (var w in extraWords) AddUnique(values, w);
            if (rest.Length == 0) return values;
            for (var i = 0; i < values.Count; i++) values[i] += rest;
            return values;
        }
        return [];
    }

    private sealed record BuiltInData(
        Dictionary<string, List<string>> Entries,
        Dictionary<string, List<string>> Emoji,
        Lazy<PackedKeyTable> Domain,
        Lazy<PackedKeyTable> Katakana);

    /// <summary>
    /// 組み込みの読み取り専用辞書 (domain-*.txt・katakana-spellings.txt) を、個別文字列を作らず本文 1 本と行位置の配列で保持する表。
    /// 同じ見出しの行が複数あっても、本文の出現順で重複を除いて候補を取り出す。
    /// </summary>
    private sealed class PackedKeyTable
    {
        private readonly string _text;
        private readonly int[] _starts;
        private readonly int[] _lengths;
        private readonly int[] _keyLengths;
        private readonly int[] _next; // 同じ見出しの次の行番号 (-1 で終端)
        private readonly HashIndex<int> _index; // 見出しの最初の行番号 + 1
        private readonly bool _tabSeparated;

        private PackedKeyTable(string text, int[] starts, int[] lengths, int[] keyLengths, bool tabSeparated)
        {
            _text = text;
            _starts = starts;
            _lengths = lengths;
            _keyLengths = keyLengths;
            _tabSeparated = tabSeparated;
            _next = new int[starts.Length];
            Array.Fill(_next, -1);

            // 見出しの最初の行をハッシュ表へ登録し、同じ見出しの続行は出現順で連結する
            _index = new(starts.Length);
            var tails = new int[starts.Length];
            for (var i = 0; i < starts.Length; i++)
            {
                var key = Key(i);
                var hash = HashIndex.Of(key);
                var head = FindHead(hash, key);
                if (head < 0)
                {
                    _index.Add(hash, i + 1);
                    tails[i] = i;
                }
                else
                {
                    _next[tails[head]] = i;
                    tails[head] = i;
                }
            }
        }

        public static PackedKeyTable FromTabText(string text)
        {
            List<int> starts = [], lengths = [], keyLengths = [];
            for (var at = 0; at < text.Length;)
            {
                var end = text.IndexOf('\n', at);
                if (end < 0) end = text.Length;
                var line = text.AsSpan(at, end - at).TrimEnd('\r');
                var lineStart = at;
                at = end + 1;
                if (line.Length == 0 || line[0] == '#') continue;
                var tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                // タブの後ろに空でない値が 1 つ以上ある行だけ登録する
                var rest = line[(tab + 1)..];
                var hasValue = false;
                for (var j = 0; j < rest.Length; j++)
                    if (rest[j] != '\t') { hasValue = true; break; }
                if (!hasValue) continue;
                starts.Add(lineStart);
                lengths.Add(line.Length);
                keyLengths.Add(tab);
            }
            return new(text, [.. starts], [.. lengths], [.. keyLengths], tabSeparated: true);
        }

        public static PackedKeyTable FromSpaceText(string text)
        {
            List<int> starts = [], lengths = [], keyLengths = [];
            for (var at = 0; at < text.Length;)
            {
                var end = text.IndexOf('\n', at);
                if (end < 0) end = text.Length;
                var line = text.AsSpan(at, end - at);
                var lineStart = at;
                at = end + 1;
                var hash = line.IndexOf('#');
                if (hash >= 0) line = line[..hash];
                line = line.TrimEnd('\r');
                var lead = 0;
                while (lead < line.Length && line[lead] == ' ') lead++;
                line = line[lead..];
                lineStart += lead;
                var space = line.IndexOf(' ');
                if (space <= 0) continue;
                var rest = line[(space + 1)..].Trim();
                if (rest.Length == 0) continue;
                starts.Add(lineStart);
                lengths.Add(line.Length);
                keyLengths.Add(space);
            }
            return new(text, [.. starts], [.. lengths], [.. keyLengths], tabSeparated: false);
        }

        private ReadOnlySpan<char> Key(int row) => _text.AsSpan(_starts[row], _keyLengths[row]);

        private int FindHead(int hash, ReadOnlySpan<char> key)
        {
            foreach (var k in _index.Candidates(hash))
                if (Key(k - 1).SequenceEqual(key)) return k - 1;
            return -1;
        }

        public bool ContainsKey(ReadOnlySpan<char> key) => FindHead(HashIndex.Of(key), key) >= 0;

        public void AppendValues(ReadOnlySpan<char> key, List<string> target)
        {
            for (var row = FindHead(HashIndex.Of(key), key); row >= 0; row = _next[row])
            {
                var rest = _text.AsSpan(_starts[row] + _keyLengths[row] + 1, _lengths[row] - _keyLengths[row] - 1);
                var sep = _tabSeparated ? '\t' : ' ';
                var i = 0;
                while (i < rest.Length)
                {
                    while (i < rest.Length && rest[i] == sep) i++;
                    var start = i;
                    while (i < rest.Length && rest[i] != sep) i++;
                    if (i > start) AddUnique(target, rest[start..i].ToString());
                }
            }
        }
    }
}
