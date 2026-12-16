// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using System.Collections.Immutable;
using Meltype.Libraries.Lexicon;

namespace Meltype.Dictionary;

/// <summary>略記標準原子量を chemical-elements.txt から取得する。</summary>
internal static class AtomicWeights
{
    private static readonly ImmutableArray<Element> Elements = [.. DictionarySource.DataLines(DictionarySource.ReadEmbedded("chemical-elements.txt"))
        .Select(line => line.Split('\t'))
        .Select(fields => new Element(fields[0], fields[1], fields[2]))];
    private static readonly FrozenDictionary<string, Element> BySymbol = Elements.ToFrozenDictionary(element => element.Symbol, StringComparer.Ordinal);

    public static ImmutableArray<Element> All => Elements;
    public static bool IsElement(string symbol) => BySymbol.ContainsKey(symbol);
    public static decimal? Get(string symbol) => BySymbol.TryGetValue(symbol, out var element) && element.Weight is { } weight ? weight : null;
    internal sealed record Element(string Reading, string Symbol, string WeightText)
    {
        public decimal? Weight => WeightText == "-" ? null : decimal.Parse(WeightText, System.Globalization.CultureInfo.InvariantCulture);
    }
}
