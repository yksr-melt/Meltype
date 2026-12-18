// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;

namespace Meltype.Conversion.Utility;

/// <summary>
/// 証券コードだけの入力 (5253) に、上場会社の社名 (カバー(株)) を出す。
/// 表は同梱した dictionaries/tables/stock-codes.txt (リリースのときに tools/make-stock-codes.ts で EDINET のコードリストから作る)。
/// 4 桁の数字はふつうの数としても打つので、変換の候補の後ろに足す。社名は時刻・設定で変わらないので、選んだら学習する。
/// 英字を含むコード (285A) は、打つと英語として確定され変換を始めないので、表に入れていない。
/// </summary>
internal sealed class StockCodeConversion : IUtilityConversion
{
    private static readonly Lazy<FrozenDictionary<string, string>> Bundled = new(() => Parse(Libraries.Lexicon.DictionarySource.ReadEmbedded("stock-codes.txt")));

    public UtilityCandidates? Convert(UtilityInput input) =>
        input.Reading is { } reading && Bundled.Value.TryGetValue(reading, out var name)
            ? new([name], UtilityPlacement.Append) { Learnable = true }
            : null;

    /// <summary>stock-codes.txt (「証券コード&lt;Tab&gt;社名」の行。行頭が # の行はコメント) を読む。</summary>
    internal static FrozenDictionary<string, string> Parse(string text) =>
        Libraries.Lexicon.DictionarySource.DataLines(text)
            .Select(line => line.Split('\t'))
            .Where(parts => parts.Length == 2)
            .ToFrozenDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
}
