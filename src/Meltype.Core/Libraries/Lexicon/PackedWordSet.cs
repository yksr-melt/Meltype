// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Meltype.Libraries.Lexicon;

/// <summary>
/// 語ごとの文字列を保持せず、連結した文字列と語の位置を持つ読み取り専用の集合。
/// 語は並べた順に持つ (重複を隣どうしで除き、HasPrefix で頭を引くため)。語そのものは、打鍵ごとに引くので語の番号をハッシュ表で引く。
/// </summary>
internal sealed class PackedWordSet
{
    private readonly string _chars;
    private readonly ImmutableArray<int> _starts; // 語 k は _chars[_starts[k].._starts[k + 1]]
    private readonly HashIndex<int> _index; // 語の番号 + 1

    private PackedWordSet(string chars, int[] starts)
    {
        (_chars, _starts) = (chars, ImmutableCollectionsMarshal.AsImmutableArray(starts));
        var index = new HashIndex<int>.Builder(Count);
        var max = 0;
        for (var k = 0; k < Count; k++)
        {
            var word = Word(k);
            if (word.Length > max) max = word.Length;
            index.Add(HashIndex.Of(word), k + 1);
        }
        MaxLength = max;
        _index = index.Build();
    }

    internal ReadOnlySpan<char> Word(int k) => _chars.AsSpan(_starts[k], _starts[k + 1] - _starts[k]);

    /// <summary>
    /// 1 行に 1 語の辞書の本文から作る。空行と # で始まる行は飛ばす。語ごとの文字列は作らない。
    /// firstField なら、行のタブより前 (readings.txt の「読み [TAB] 活用の種類」の読み) を語にする。
    /// </summary>
    public static PackedWordSet FromLines(string text, bool firstField = false)
    {
        var words = new List<(int Start, int Length)>();
        foreach (var (start, rawLine) in DictionarySource.ScanDataLines(text))
        {
            var line = rawLine;
            if (firstField)
            {
                var tab = line.IndexOf('\t');
                if (tab >= 0) line = line[..tab];
            }
            var trimmed = line.Trim();
            if (!trimmed.IsEmpty)
            {
                var leading = line.Length - line.TrimStart().Length;
                words.Add((start + leading, trimmed.Length));
            }
        }
        return Pack(text, words);
    }

    /// <summary>語の一覧から作る (活用した形など、作って足す語)。</summary>
    public static PackedWordSet FromWords(IEnumerable<string> words)
    {
        // 作った語は並んでいないので、文字列のまま並べてから詰める (Pack で位置を並べ替えるより速い。順序はどちらも UTF-16 の符号単位の順)
        var sorted = new List<string>(words);
        sorted.Sort(StringComparer.Ordinal);
        var text = new System.Text.StringBuilder();
        var positions = new List<(int Start, int Length)>();
        foreach (var word in sorted)
        {
            positions.Add((text.Length, word.Length));
            text.Append(word);
        }
        return Pack(text.ToString(), positions);
    }

    /// <summary>text の中の語 (始まりと長さ) を並べ、重複を除いて詰める。</summary>
    private static PackedWordSet Pack(string text, List<(int Start, int Length)> words)
    {
        int Compare((int Start, int Length) a, (int Start, int Length) b) =>
            text.AsSpan(a.Start, a.Length).SequenceCompareTo(text.AsSpan(b.Start, b.Length));
        // 辞書の本文はたいてい並べて書いてある。Sort は並んだ列でも n log n 回比べるので、並んだ頭は並べ直さず、後ろ (並べた辞書の後ろに足した語の辞書の語) だけ並べて併合する
        var head = 1;
        while (head < words.Count && Compare(words[head - 1], words[head]) <= 0) head++;
        if (head < words.Count)
        {
            var tail = words.GetRange(head, words.Count - head);
            tail.Sort(Compare);
            var merged = new List<(int Start, int Length)>(words.Count);
            int i = 0, j = 0;
            while (i < head && j < tail.Count) merged.Add(Compare(words[i], tail[j]) <= 0 ? words[i++] : tail[j++]);
            merged.AddRange(words.Skip(i).Take(head - i));
            merged.AddRange(tail.Skip(j));
            words = merged;
        }
        var buffer = new char[words.Sum(w => w.Length)];
        var starts = new List<int>(words.Count + 1) { 0 };
        var length = 0;
        foreach (var (start, count) in words)
        {
            var word = text.AsSpan(start, count);
            // 並べたので、重複は直前に入れた語と比べれば除ける
            if (starts.Count > 1 && buffer.AsSpan(starts[^2], length - starts[^2]).SequenceEqual(word)) continue;
            word.CopyTo(buffer.AsSpan(length));
            length += word.Length;
            starts.Add(length);
        }
        return new PackedWordSet(new string(buffer, 0, length), [.. starts]);
    }

    public int Count => _starts.Length - 1;

    public int MaxLength { get; }

    public bool Contains(ReadOnlySpan<char> word)
    {
        foreach (var k in _index.Candidates(HashIndex.Of(word)))
        {
            if (Word(k - 1).SequenceEqual(word)) return true;
        }
        return false;
    }

    /// <summary>prefix で始まる語があるか (prefix 自体が語の場合も true)。語は並べた順なので、prefix 以上の最初の語を見る。</summary>
    public bool HasPrefix(ReadOnlySpan<char> prefix)
    {
        var first = LowerBound(prefix);
        return first < Count && Word(first).StartsWith(prefix);
    }

    /// <summary>語が prefix 以上になる最初の位置。予測はここから一致する語を順に読む。</summary>
    internal int LowerBound(ReadOnlySpan<char> prefix)
    {
        var (low, high) = (0, Count);
        while (low < high)
        {
            var middle = (low + high) >>> 1;
            if (Word(middle).SequenceCompareTo(prefix) < 0) low = middle + 1;
            else high = middle;
        }
        return low;
    }
}
