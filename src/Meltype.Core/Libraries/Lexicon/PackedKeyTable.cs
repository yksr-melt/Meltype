// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Meltype.Libraries.Lexicon;

/// <summary>
/// 「見出し → 複数の値」の辞書を、個別の文字列を作らず本文 1 本と行位置の配列で保持する読み取り専用の表。
/// 同じ見出しの行が複数あっても、本文の出現順で重複を除いて値を取り出す。
/// </summary>
internal sealed class PackedKeyTable
{
    public static PackedKeyTable Empty { get; } = new("", [], [], [], tabSeparated: true);

    private readonly string _text;
    private readonly ImmutableArray<int> _starts;
    private readonly ImmutableArray<int> _lengths;
    private readonly ImmutableArray<int> _keyLengths;
    private readonly ImmutableArray<int> _next; // 同じ見出しの次の行番号 (-1 で終端)
    private readonly HashIndex<int> _index; // 見出しの最初の行番号 + 1
    private readonly bool _tabSeparated;

    private PackedKeyTable(string text, int[] starts, int[] lengths, int[] keyLengths, bool tabSeparated)
    {
        _text = text;
        _starts = ImmutableCollectionsMarshal.AsImmutableArray(starts);
        _lengths = ImmutableCollectionsMarshal.AsImmutableArray(lengths);
        _keyLengths = ImmutableCollectionsMarshal.AsImmutableArray(keyLengths);
        _tabSeparated = tabSeparated;
        var next = new int[starts.Length];
        Array.Fill(next, -1);

        // 見出しの最初の行をハッシュ表へ登録し、同じ見出しの続行は出現順で連結する
        var index = new HashIndex<int>.Builder(starts.Length);
        var tails = new int[starts.Length];
        var uniqueKeys = 0;
        for (var i = 0; i < starts.Length; i++)
        {
            var key = Key(i);
            var hash = HashIndex.Of(key);
            var head = FindHead(index.Candidates(hash), key);
            if (head < 0)
            {
                index.Add(hash, i + 1);
                tails[i] = i;
                uniqueKeys++;
            }
            else
            {
                next[tails[head]] = i;
                tails[head] = i;
            }
        }
        Count = uniqueKeys;
        _next = ImmutableCollectionsMarshal.AsImmutableArray(next);
        _index = index.Build();
    }

    /// <summary>異なる見出しの数。</summary>
    public int Count { get; }

    /// <summary>タブ区切り・行頭 # コメントの本文 (emoji.txt・domain-*.txt など) から作る。</summary>
    public static PackedKeyTable FromTabText(string text)
    {
        List<int> starts = [], lengths = [], keyLengths = [];
        foreach (var (lineStart, line) in DictionarySource.ScanDataLines(text))
        {
            var tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            var rawKey = line[..tab];
            var key = rawKey.Trim();
            if (key.IsEmpty) continue;
            var rest = line[(tab + 1)..];
            var hasValue = false;
            foreach (var range in rest.Split('\t'))
            {
                if (!rest[range].Trim().IsEmpty) { hasValue = true; break; }
            }
            if (!hasValue) continue;
            var keyLead = rawKey.Length - rawKey.TrimStart().Length;
            starts.Add(lineStart + keyLead);
            lengths.Add(line.Length - keyLead);
            keyLengths.Add(key.Length);
        }
        return starts.Count == 0 ? Empty : new(text, [.. starts], [.. lengths], [.. keyLengths], tabSeparated: true);
    }

    /// <summary>空白区切り・行内 # コメントの本文 (candidates.txt・katakana-spellings.txt など) から作る。</summary>
    public static PackedKeyTable FromSpaceText(string text)
    {
        List<int> starts = [], lengths = [], keyLengths = [];
        foreach (var (lineStart, rawLine) in DictionarySource.ScanLinesWithoutComments(text))
        {
            var i = 0;
            while (i < rawLine.Length && DictionarySource.IsSpaceSeparator(rawLine[i])) i++;
            var keyStart = i;
            while (i < rawLine.Length && !DictionarySource.IsSpaceSeparator(rawLine[i])) i++;
            var keyLength = i - keyStart;
            if (keyLength == 0) continue;
            var end = rawLine.Length;
            while (end > i && DictionarySource.IsSpaceSeparator(rawLine[end - 1])) end--;
            if (end == i) continue;
            starts.Add(lineStart + keyStart);
            lengths.Add(end - keyStart);
            keyLengths.Add(keyLength);
        }
        return starts.Count == 0 ? Empty : new(text, [.. starts], [.. lengths], [.. keyLengths], tabSeparated: false);
    }

    private ReadOnlySpan<char> Key(int row) => _text.AsSpan(_starts[row], _keyLengths[row]);

    private int FindHead(int hash, ReadOnlySpan<char> key) => FindHead(_index.Candidates(hash), key);

    private int FindHead(HashIndex<int>.Enumerator candidates, ReadOnlySpan<char> key)
    {
        if (_starts.Length == 0) return -1;
        foreach (var k in candidates)
        {
            if (Key(k - 1).SequenceEqual(key)) return k - 1;
        }
        return -1;
    }

    public bool ContainsKey(ReadOnlySpan<char> key) => FindHead(HashIndex.Of(key), key) >= 0;

    /// <summary>この表の見出しのうち、<paramref name="other"/> に含まれない見出しの数。</summary>
    public int CountKeysNotIn(PackedKeyTable other)
    {
        var count = 0;
        for (var i = 0; i < _starts.Length; i++)
        {
            var key = Key(i);
            if (FindHead(HashIndex.Of(key), key) == i && !other.ContainsKey(key)) count++;
        }
        return count;
    }

    /// <summary><paramref name="key"/> に対応する値の一覧。無ければ空。</summary>
    public IReadOnlyList<string> Lookup(ReadOnlySpan<char> key)
    {
        var head = FindHead(HashIndex.Of(key), key);
        if (head < 0) return [];
        var result = new List<string>();
        AppendFromHead(head, result);
        return result;
    }

    /// <summary><paramref name="key"/> に対応する値を、重複を除いて <paramref name="target"/> の末尾に足す。</summary>
    public void AppendValues(ReadOnlySpan<char> key, List<string> target)
    {
        var head = FindHead(HashIndex.Of(key), key);
        if (head >= 0) AppendFromHead(head, target);
    }

    private void AppendFromHead(int head, List<string> target)
    {
        for (var row = head; row >= 0; row = _next[row])
        {
            var afterKey = _text.AsSpan(_starts[row] + _keyLengths[row], _lengths[row] - _keyLengths[row]);
            if (_tabSeparated)
            {
                var tab = afterKey.IndexOf('\t');
                if (tab < 0) continue;
                var rest = afterKey[(tab + 1)..];
                foreach (var range in rest.Split('\t'))
                {
                    var field = rest[range].Trim();
                    if (!field.IsEmpty) AddUnique(target, field.ToString());
                }
            }
            else
            {
                var i = 0;
                while (i < afterKey.Length)
                {
                    while (i < afterKey.Length && DictionarySource.IsSpaceSeparator(afterKey[i])) i++;
                    var start = i;
                    while (i < afterKey.Length && !DictionarySource.IsSpaceSeparator(afterKey[i])) i++;
                    if (i > start) AddUnique(target, afterKey[start..i].ToString());
                }
            }
        }
    }

    private static void AddUnique(List<string> target, string value)
    {
        if (!target.Contains(value)) target.Add(value);
    }
}
