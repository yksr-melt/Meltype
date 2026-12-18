// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using System.Collections.Immutable;
using Meltype.Libraries.Lexicon;

namespace Meltype.Dictionary;

/// <summary>
/// 英字の略語と日本語の正式名 (dictionaries/tables/abbreviations.txt。tools/make-abbreviations.ts で Wikidata から作った表、CC0)。
/// 候補に略語か正式名があれば、もう一方を括弧で添えた形 (NATO → NATO(北大西洋条約機構)、北大西洋条約機構 → 北大西洋条約機構(NATO)) を候補に足すのに使う。
/// 読みは持たず、候補の文字で引く。略語の読み (なとー) も正式名の読みも、変換エンジンが候補にした語から引けるので。
/// </summary>
internal static class Abbreviations
{
    private static readonly Lazy<FrozenDictionary<string, ImmutableArray<string>>> Bundled = new(() => Parse(DictionarySource.ReadEmbedded("abbreviations.txt")));

    /// <summary>candidates の中の略語・正式名に、もう一方を括弧で添えた形。candidates の順に並べ、candidates にあるものは除く。</summary>
    public static IEnumerable<string> Spelled(IReadOnlyList<string> candidates) =>
        candidates.SelectMany(c => Bundled.Value.GetValueOrDefault(c, [])).Distinct(StringComparer.Ordinal).Where(s => !candidates.Contains(s));

    /// <summary>abbreviations.txt (「略語&lt;Tab&gt;正式名」の行。行頭が # の行はコメント) を、引く語 → 添えた形 の表にする。</summary>
    internal static FrozenDictionary<string, ImmutableArray<string>> Parse(string text) =>
        DictionarySource.DataLines(text)
            .Select(line => line.Split('\t'))
            .Where(parts => parts.Length == 2)
            .SelectMany(parts => new[] { (Key: parts[0], Spelled: $"{parts[0]}({parts[1]})"), (Key: parts[1], Spelled: $"{parts[1]}({parts[0]})") })
            .GroupBy(pair => pair.Key, StringComparer.Ordinal)
            .ToFrozenDictionary(group => group.Key, group => group.Select(pair => pair.Spelled).ToImmutableArray(), StringComparer.Ordinal);
}
