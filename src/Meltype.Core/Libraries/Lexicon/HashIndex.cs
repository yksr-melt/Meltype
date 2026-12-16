// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Meltype.Libraries.Lexicon;

internal static class HashIndex
{
    /// <summary>文字列のハッシュ。UTF-16 コード単位で FNV-1a を計算し、上位ビットを下位にも混ぜる。</summary>
    public static int Of(ReadOnlySpan<char> text)
    {
        var hash = 2166136261u;
        foreach (var c in text) hash = (hash ^ c) * 16777619u;
        return (int)(hash ^ (hash >> 15));
    }
}

/// <summary>
/// 文字列を表す値 (語の番号など。default は空き) を、その文字列のハッシュで引く表。表は文字列を持たず、
/// 値から文字列を取り出して比べるのは呼ぶ側。線形探索で衝突を解決し、検索の終端になる空きを必ず残す。
/// 作るときは <see cref="Builder"/> に入れ、入れ終えたら書き換えられない表にする。
/// </summary>
internal sealed class HashIndex<T> where T : unmanaged, IEquatable<T>
{
    private readonly ImmutableArray<T> _slots;

    private HashIndex(ImmutableArray<T> slots) => _slots = slots;

    /// <summary>ハッシュが hash の文字列を表すかもしれない値 (ハッシュの位置から空きまで)。</summary>
    public Enumerator Candidates(int hash) => new(_slots.AsSpan(), hash);

    /// <summary>count 個入れても 3/4 までしか埋まらない大きさで作る。入れ終えたら <see cref="Build"/> を呼び、その後は使わない。</summary>
    internal sealed class Builder(int count)
    {
        private readonly T[] _slots = new T[(int)Math.Max(4, BitOperations.RoundUpToPowerOf2((uint)(count + count / 3 + 1)))];

        public void Add(int hash, T value)
        {
            var mask = _slots.Length - 1;
            var slot = hash & mask;
            while (!_slots[slot].Equals(default)) slot = (slot + 1) & mask;
            _slots[slot] = value;
        }

        public Enumerator Candidates(int hash) => new(_slots, hash);

        public HashIndex<T> Build() => new(ImmutableCollectionsMarshal.AsImmutableArray(_slots));
    }

    public ref struct Enumerator(ReadOnlySpan<T> slots, int hash)
    {
        private readonly ReadOnlySpan<T> _slots = slots;
        private readonly int _mask = slots.Length - 1;
        private int _slot = (hash - 1) & (slots.Length - 1);

        public readonly T Current => _slots[_slot];

        public bool MoveNext()
        {
            _slot = (_slot + 1) & _mask;
            return !_slots[_slot].Equals(default);
        }

        public readonly Enumerator GetEnumerator() => this;
    }
}
