// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;

namespace Meltype.Detection;

/// <summary>
/// 綴り → かな の表を、1 文字ずつ進む状態遷移 (トライ木) にしたもの。作った後は変わらない。
/// 部分文字列を切り出して表を引く代わりに文字を 1 つずつ辿るので、最長一致と「綴りの打ちかけか」が同じ 1 回の走査で分かる。
/// </summary>
internal sealed class SpellingTrie
{
    private sealed record Node(FrozenDictionary<char, Node> Next, string? Kana);

    // 作る途中の節。綴りを全部入れてから、書き換えられない Node にする
    private sealed class Building
    {
        public Dictionary<char, Building> Next { get; } = [];
        public string? Kana { get; set; }

        public Node Freeze() => new(Next.ToFrozenDictionary(e => e.Key, e => e.Value.Freeze()), Kana);
    }

    private readonly Node _root;

    public SpellingTrie(IEnumerable<KeyValuePair<string, string>> spellings)
    {
        var root = new Building();
        foreach (var (spelling, kana) in spellings)
        {
            var node = root;
            foreach (var c in spelling)
            {
                if (!node.Next.TryGetValue(c, out var next)) node.Next[c] = next = new Building();
                node = next;
            }
            node.Kana = kana;
        }
        _root = root.Freeze();
    }

    /// <summary>text の start から始まる、いちばん長い綴りの長さとかな。無ければ長さ 0。</summary>
    public (int Length, string? Kana) Longest(string text, int start)
    {
        var (length, kana) = (0, (string?)null);
        var node = _root;
        for (var i = start; i < text.Length && node.Next.TryGetValue(text[i], out node); i++)
        {
            if (node.Kana is not null) (length, kana) = (i - start + 1, node.Kana);
        }
        return (length, kana);
    }

    /// <summary>text の start から末尾までが、ある綴りの途中まで (それより長い綴りがある) か。綴りとして完成していても続きがあれば true。</summary>
    public bool IsPrefix(string text, int start) => Walk(text, start) is { Next.Count: > 0 };

    /// <summary>text の start から末尾までが綴りの途中までで、それ自体は綴りでない (続きを待つしかない) か。</summary>
    public bool IsOnlyPrefix(string text, int start) => Walk(text, start) is { Next.Count: > 0, Kana: null };

    private Node? Walk(string text, int start)
    {
        var node = _root;
        for (var i = start; i < text.Length; i++)
        {
            if (!node.Next.TryGetValue(text[i], out node)) return null;
        }
        return node;
    }
}
