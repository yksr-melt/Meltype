// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using Meltype.Config;

namespace Meltype.Notation;

/// <summary>
/// 設定「記号の形」(<see cref="Settings.Symbols"/>) を、打った記号 1 文字ごとの形にしたもの。形の無い記号は Meltype が決める。
/// 同じ設定から作ったものは等しい (入力の途中で読み直すかを比べる)。
/// </summary>
internal sealed class SymbolStyle : IEquatable<SymbolStyle>
{
    public static readonly SymbolStyle Auto = new(FrozenDictionary<char, char>.Empty, "");

    private readonly FrozenDictionary<char, char> _fixed;

    /// <summary>形を決めた記号と形を並べた文字列 (区間分けの控えのキーにも使う)。</summary>
    public string Key { get; }

    private SymbolStyle(FrozenDictionary<char, char> fixedForms, string key)
    {
        _fixed = fixedForms;
        Key = key;
    }

    /// <summary>設定の値から作る。値は <see cref="Settings.Normalize"/> が <see cref="SymbolRow.IsValid"/> のものだけにしている。</summary>
    public static SymbolStyle Of(IReadOnlyDictionary<string, string> symbols)
    {
        if (symbols.Count == 0) return Auto;
        var forms = new Dictionary<char, char>();
        foreach (var (typed, form) in symbols.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!SymbolRow.IsValid(typed, form)) throw new ArgumentException($"記号の形の設定 {typed} → {form} は選べる形でない", nameof(symbols));
            for (var i = 0; i < typed.Length; i++) forms[typed[i]] = form[i];
        }
        return new(forms.ToFrozenDictionary(), string.Concat(forms.Select(p => $"{p.Key}{p.Value}")));
    }

    /// <summary>打った記号 c に決めた形。Meltype が決める記号なら null。</summary>
    public char? Fixed(char c) => _fixed.TryGetValue(c, out var form) ? form : null;

    public bool Equals(SymbolStyle? other) => other is not null && Key == other.Key;

    public override bool Equals(object? obj) => Equals(obj as SymbolStyle);

    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);
}
