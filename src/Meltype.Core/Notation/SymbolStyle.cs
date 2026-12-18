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
    public static readonly SymbolStyle Auto = new(FrozenDictionary<char, (char Open, char Close)>.Empty, "");

    // 打った記号ごとの、開きと閉じの形。引用符 (" ') は開きと閉じが同じキーなので、組の行 ("" → “”) の 2 文字を開きと閉じに分ける。ほかの記号は開きと閉じが同じ形
    private readonly FrozenDictionary<char, (char Open, char Close)> _fixed;

    /// <summary>形を決めた記号と形を並べた文字列 (区間分けの控えのキーにも使う)。</summary>
    public string Key { get; }

    private SymbolStyle(FrozenDictionary<char, (char Open, char Close)> fixedForms, string key)
    {
        _fixed = fixedForms;
        Key = key;
    }

    /// <summary>設定の値から作る。値は <see cref="Settings.Normalize"/> が <see cref="SymbolRow.IsValid"/> のものだけにしている。</summary>
    public static SymbolStyle Of(IReadOnlyDictionary<string, string> symbols)
    {
        if (symbols.Count == 0) return Auto;
        var forms = new Dictionary<char, (char Open, char Close)>();
        foreach (var (typed, form) in symbols.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!SymbolRow.IsValid(typed, form)) throw new ArgumentException($"記号の形の設定 {typed} → {form} は選べる形でない", nameof(symbols));
            if (typed is [var quote, var same] && quote == same) forms[quote] = (form[0], form[1]);
            else for (var i = 0; i < typed.Length; i++) forms[typed[i]] = (form[i], form[i]);
        }
        return new(forms.ToFrozenDictionary(), string.Concat(forms.Select(p => $"{p.Key}{p.Value.Open}{p.Value.Close}")));
    }

    /// <summary>打った記号 c に決めた形。closing は引用符を閉じる位置か (ほかの記号は開きと閉じが同じ形)。Meltype が決める記号なら null。</summary>
    public char? Fixed(char c, bool closing) => _fixed.TryGetValue(c, out var form) ? closing ? form.Close : form.Open : null;

    /// <summary>打った記号 c の形を設定で決めたか。</summary>
    public bool IsFixed(char c) => _fixed.ContainsKey(c);

    public bool Equals(SymbolStyle? other) => other is not null && Key == other.Key;

    public override bool Equals(object? obj) => Equals(obj as SymbolStyle);

    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);
}
