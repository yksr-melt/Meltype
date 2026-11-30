// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Libraries.Lexicon;

namespace Meltype.Dictionary;

/// <summary>物質名一覧を読み、登録済みの化学式と質量候補だけを返す。</summary>
internal static class ChemicalNameCatalog
{
    private static readonly Lazy<Dictionary<string, IReadOnlyList<string>>> Entries = new(Load);

    public static IReadOnlyList<string> Lookup(string reading) => Entries.Value.GetValueOrDefault(Normalize(reading), []);

    private static Dictionary<string, IReadOnlyList<string>> Load()
    {
        var names = new Dictionary<string, List<(string Formula, string Kind)>>(StringComparer.Ordinal);
        foreach (var line in DictionarySource.DataLines(DictionarySource.ReadEmbedded("chemical-compounds.txt")))
        {
            var fields = line.Split('\t');
            if (fields.Length > 0 && fields[0] == "ひらがな") continue;
            if (fields.Length != 4) throw new InvalidDataException("chemical-compounds.txt は読み・日本語名・化学式・質量種別の4列が必要です。");
            var compound = (fields[2].Replace('・', '·'), fields[3]);
            Add(fields[0], compound);
            if (TryUnqualifiedReadingAlias(fields[0], fields[1], out var readingAlias)) Add(readingAlias, compound);
        }

        return names.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value.SelectMany(compound => Format(compound.Formula, compound.Kind)).Distinct(StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);

        void Add(string alias, (string Formula, string Kind) compound)
        {
            alias = Normalize(alias);
            if (alias.Length == 0) return;
            if (!names.TryGetValue(alias, out var items)) names.Add(alias, items = []);
            if (!items.Contains(compound)) items.Add(compound);
        }
    }

    private static IReadOnlyList<string> Format(string formula, string kind)
    {
        var shown = ChemicalFormula.ToSubscript(formula);
        return kind is ("MW" or "FW") && ChemicalFormula.TryCalculateMass(formula, out var mass)
            ? [shown, $"{shown} ({kind}={mass.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture)})"]
            : [shown];
    }

    private static bool TryUnqualifiedReadingAlias(string reading, string name, out string readingAlias)
    {
        name = Normalize(name);
        var open = name.LastIndexOf('(');
        if (open >= 0 && name.EndsWith(')') && name[open..] is "(i)" or "(ii)" or "(iii)" or "(iv)" or "(v)" or "(vi)" or "(vii)" or "(viii)" or "(ix)" or "(x)")
        {
            readingAlias = reading.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            return true;
        }
        readingAlias = "";
        return false;
    }

    private static string Normalize(string text) => string.Concat(text.Normalize(System.Text.NormalizationForm.FormKC).Trim().ToLowerInvariant()
        .Where(character => !char.IsWhiteSpace(character))
        .Select(character => character is >= '\u30a1' and <= '\u30f6' ? (char)(character - 0x60) : character));
}
