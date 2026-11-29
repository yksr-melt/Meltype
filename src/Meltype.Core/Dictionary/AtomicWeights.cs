// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 rankoi

using System.Globalization;
using Meltype.Libraries.Lexicon;

namespace Meltype.Dictionary;

/// <summary>略記標準原子量を chemical-elements.txt から取得する。</summary>
internal sealed class AtomicWeights
{
    private static readonly IReadOnlyDictionary<string, decimal> Standard = DictionarySource.DataLines(DictionarySource.ReadEmbedded("chemical-elements.txt"))
        .Select(line => line.Split('\t')).Where(fields => fields.Length >= 3 && fields[2] != "-")
        .ToDictionary(fields => fields[1], fields => decimal.Parse(fields[2], CultureInfo.InvariantCulture), StringComparer.Ordinal);

    public AtomicWeights(string? _) { }
    public static decimal? Get(string symbol) => Standard.GetValueOrDefault(symbol);
}
