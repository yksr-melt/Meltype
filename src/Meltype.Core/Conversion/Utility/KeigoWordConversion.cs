// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using System.Collections.Immutable;
using Meltype.Libraries.Lexicon;

namespace Meltype.Conversion.Utility;

/// <summary>よく使う動詞の言い切りの形の読み全体を変換すると、尊敬語・謙譲語を候補に足す (dictionaries/tables/keigo-words.txt)。</summary>
internal sealed class KeigoWordConversion : IUtilityConversion
{
    private static readonly Lazy<FrozenDictionary<string, ImmutableArray<string>>> Words = new(() =>
        DictionarySource.DataLines(DictionarySource.ReadEmbedded("keigo-words.txt"))
            .Select(line => line.Split('\t'))
            .ToFrozenDictionary(fields => fields[0], fields => fields.AsSpan(1).ToImmutableArray(), StringComparer.Ordinal));

    public UtilityCandidates? Convert(UtilityInput input) =>
        input.Reading is { } reading && Words.Value.TryGetValue(reading, out var candidates)
            ? new(candidates, UtilityPlacement.AfterFirst) { Learnable = true } : null;
}
