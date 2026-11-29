// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 rankoi

using System.Globalization;
using Meltype.Libraries.Lexicon;

namespace Meltype.Dictionary;

/// <summary>物質名一覧を読み、登録済みの化学式と質量候補だけを返す。</summary>
internal static class ChemicalNameCatalog
{
    private static readonly Lazy<Dictionary<string, IReadOnlyList<string>>> Entries = new(Load);

    public static IReadOnlyList<string> Lookup(string reading) => Entries.Value.GetValueOrDefault(Normalize(reading), []);

    private static Dictionary<string, IReadOnlyList<string>> Load()
    {
        var elements = DictionarySource.DataLines(DictionarySource.ReadEmbedded("chemical-elements.txt"))
            .Select(line => line.Split('\t'))
            .Where(fields => fields.Length >= 3 && fields[2] != "-")
            .ToDictionary(fields => fields[1], fields => decimal.Parse(fields[2], CultureInfo.InvariantCulture), StringComparer.Ordinal);
        var names = new Dictionary<string, List<(string Formula, string Kind)>>(StringComparer.Ordinal);
        foreach (var line in DictionarySource.DataLines(DictionarySource.ReadEmbedded("chemical-compounds.txt")))
        {
            var fields = line.Split('\t');
            if (fields.Length > 0 && fields[0] == "ひらがな") continue;
            if (fields.Length != 4) throw new InvalidDataException("chemical-compounds.txt は読み・日本語名・化学式・質量種別の4列が必要です。");
            var compound = (fields[2].Replace('・', '·'), fields[3]);
            Add(fields[0], compound);
            Add(fields[1], compound);
            if (TryUnqualifiedAliases(fields[0], fields[1], out var readingAlias, out var nameAlias))
            {
                Add(readingAlias, compound);
                Add(nameAlias, compound);
            }
        }

        return names.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value.SelectMany(compound => Format(compound.Formula, compound.Kind, elements)).Distinct(StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);

        void Add(string alias, (string Formula, string Kind) compound)
        {
            alias = Normalize(alias);
            if (alias.Length == 0) return;
            if (!names.TryGetValue(alias, out var items)) names.Add(alias, items = []);
            if (!items.Contains(compound)) items.Add(compound);
        }
    }

    private static IReadOnlyList<string> Format(string formula, string kind, Dictionary<string, decimal> elements)
    {
        var shown = ChemicalFormula.ToSubscript(formula);
        if (kind is not ("MW" or "FW") || !ChemicalFormula.TryParse(formula.Replace("=", "", StringComparison.Ordinal).Replace("≡", "", StringComparison.Ordinal), out var counts)) return [shown];
        decimal mass = 0;
        foreach (var (symbol, count) in counts)
        {
            if (!elements.TryGetValue(symbol, out var weight)) return [shown];
            mass += weight * count;
        }
        return [shown, $"{shown} ({kind}={mass.ToString("0.######", CultureInfo.InvariantCulture)})"];
    }

    private static bool TryUnqualifiedAliases(string reading, string name, out string readingAlias, out string nameAlias)
    {
        name = Normalize(name);
        var open = name.LastIndexOf('(');
        if (open >= 0 && name.EndsWith(')') && name[open..] is "(i)" or "(ii)" or "(iii)" or "(iv)" or "(v)" or "(vi)" or "(vii)" or "(viii)" or "(ix)" or "(x)")
        {
            nameAlias = name[..open];
            readingAlias = reading.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            return true;
        }
        readingAlias = nameAlias = "";
        return false;
    }

    private static string Normalize(string text) => string.Concat(text.Normalize(System.Text.NormalizationForm.FormKC).Trim().ToLowerInvariant()
        .Where(character => !char.IsWhiteSpace(character))
        .Select(character => character is >= '\u30a1' and <= '\u30f6' ? (char)(character - 0x60) : character));
}
