// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using System.Collections.Immutable;
using Meltype.Libraries.Lexicon;

namespace Meltype.Detection;

/// <summary>単語集合と、その全 prefix の集合。判定はフックのスレッドで走るので O(1) で引けるようにしておく。</summary>
internal sealed class WordList
{
    private readonly FrozenSet<string> _words;
    private readonly ImmutableArray<string> _wordsByIndex;
    // prefix の文字列を複製せず、元の語の番号と長さで引く。
    // 上位 32 ビットが _wordsByIndex の番号、下位 32 ビットが長さ (1 以上なので 0 にはならない)。
    private readonly HashIndex<long> _prefixes;

    public WordList() : this([])
    {
    }

    /// <summary>頭の数を先に数えて、頭の表を 1 回で作る。</summary>
    public WordList(IEnumerable<string> words)
    {
        var unique = new HashSet<string>(StringComparer.Ordinal);
        _wordsByIndex = [.. words.Where(w => w.Length > 0 && unique.Add(w))];
        _words = unique.ToFrozenSet(StringComparer.Ordinal);
        var prefixes = new HashIndex<long>.Builder(CountPrefixes());
        for (var k = 0; k < _wordsByIndex.Length; k++)
        {
            var word = _wordsByIndex[k];
            for (var i = 1; i <= word.Length; i++)
            {
                var prefix = word.AsSpan(0, i);
                var hash = HashIndex.Of(prefix);
                if (HasPrefix(prefixes.Candidates(hash), prefix)) continue;
                prefixes.Add(hash, (long)k << 32 | (uint)i);
            }
        }
        _prefixes = prefixes.Build();
    }

    public int Count => _words.Count;
    public IEnumerable<string> Words => _words;

    /// <summary>頭 (語そのものを含む) の数。並べると、ある語で初めて出る頭は、直前の語と共通する長さより長いものだけ。</summary>
    private int CountPrefixes()
    {
        var sorted = _wordsByIndex.Sort(StringComparer.Ordinal);
        var count = 0;
        for (var k = 0; k < sorted.Length; k++) count += sorted[k].Length - (k == 0 ? 0 : sorted[k].AsSpan().CommonPrefixLength(sorted[k - 1]));
        return count;
    }

    public bool ContainsWord(string text) => _words.Contains(text);
    internal bool ContainsWord(ReadOnlySpan<char> text) => _words.GetAlternateLookup<ReadOnlySpan<char>>().Contains(text);

    /// <summary>text で始まる単語があるか (text 自体が単語の場合も true)。</summary>
    public bool HasPrefix(string text) => HasPrefix(text.AsSpan());
    internal bool HasPrefix(ReadOnlySpan<char> text) => HasPrefix(_prefixes.Candidates(HashIndex.Of(text)), text);

    private bool HasPrefix(HashIndex<long>.Enumerator candidates, ReadOnlySpan<char> text)
    {
        foreach (var entry in candidates)
        {
            if (PrefixAt(entry).SequenceEqual(text)) return true;
        }
        return false;
    }

    private ReadOnlySpan<char> PrefixAt(long entry) => _wordsByIndex[(int)(entry >> 32)].AsSpan(0, (int)(uint)entry);
}
