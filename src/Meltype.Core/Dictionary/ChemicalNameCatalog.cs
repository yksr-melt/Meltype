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
            if (fields.Length != 5) throw new InvalidDataException("chemical-compounds.txt は読み・日本語名・化学式・質量種別・出典の5列が必要です。");
            var compound = (fields[2].Replace('・', '·'), fields[3]);
            Add(fields[0], compound);
            if (TryHydrateReadingAlias(fields[0], out var hydrateReadingAlias)) Add(hydrateReadingAlias, compound);
            if (TryUnqualifiedReadingAlias(fields[0], fields[1], out var readingAlias)) Add(readingAlias, compound);
            foreach (var ionReadingAlias in IonReadingAliases(fields[0], fields[1])) Add(ionReadingAlias, compound);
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
        if (kind is not ("MW" or "FW")) return [shown];
        if (!ChemicalFormula.TryCalculateMass(formula, out var mass))
            throw new InvalidDataException($"chemical-compounds.txt: 質量種別 {kind} の式「{formula}」を計算できません。");
        return [shown, $"{shown} ({kind}={mass.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture)})"];
    }

    private static bool TryHydrateReadingAlias(string reading, out string readingAlias)
    {
        readingAlias = "";
        const string ending = "すいわぶつ";
        if (!reading.EndsWith(ending, StringComparison.Ordinal)) return false;
        // 辞書には水和数の数字表記だけを置き、読みの違いはここで別名にする。十水和物は「じゅっすいわぶつ」と読む。
        var numberStart = reading.Length - ending.Length;
        while (numberStart > 0 && char.IsAsciiDigit(reading[numberStart - 1])) numberStart--;
        if (numberStart == reading.Length - ending.Length) return false;
        var number = reading[numberStart..^ending.Length];
        var spokenNumber = number switch
        {
            "1" => "いち",
            "2" => "に",
            "3" => "さん",
            "4" => "よん",
            "5" => "ご",
            "6" => "ろく",
            "7" => "なな",
            "8" => "はち",
            "9" => "きゅう",
            "10" => "じゅっ",
            _ => "",
        };
        if (spokenNumber.Length == 0) return false;
        readingAlias = reading[..numberStart] + spokenNumber + ending;
        return true;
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

    private static IEnumerable<string> IonReadingAliases(string reading, string name)
    {
        name = Normalize(name);
        var romanStart = name.LastIndexOf('(');
        var romanEnd = name.IndexOf(')', romanStart + 1);
        if (romanStart < 0 || romanEnd < 0 || !name.EndsWith("いおん", StringComparison.Ordinal)) yield break;

        var (valence, spokenValence) = name[(romanStart + 1)..romanEnd] switch
        {
            "i" => ("1", "いち"),
            "ii" => ("2", "に"),
            "iii" => ("3", "さん"),
            "iv" => ("4", "よん"),
            "v" => ("5", "ご"),
            "vi" => ("6", "ろく"),
            "vii" => ("7", "なな"),
            "viii" => ("8", "はち"),
            "ix" => ("9", "きゅう"),
            "x" => ("10", "じゅう"),
            _ => ("", ""),
        };
        if (valence.Length == 0) yield break;

        reading = Normalize(reading);
        var ending = reading.EndsWith("さんいおん", StringComparison.Ordinal) ? "さんいおん" : "いおん";
        if (!reading.EndsWith(ending, StringComparison.Ordinal)) yield break;
        var numberStart = reading.Length - ending.Length;
        while (numberStart > 0 && char.IsAsciiDigit(reading[numberStart - 1])) numberStart--;
        if (numberStart == reading.Length - ending.Length || reading[numberStart..^ending.Length] != valence) yield break;

        var stem = reading[..numberStart];
        yield return stem + ending;
        if (spokenValence.Length > 0) yield return stem + spokenValence + ending;
    }

    private static string Normalize(string text) => string.Concat(text.Normalize(System.Text.NormalizationForm.FormKC).Trim().ToLowerInvariant()
        .Where(character => !char.IsWhiteSpace(character))
        .Select(character => character is >= '\u30a1' and <= '\u30f6' ? (char)(character - 0x60) : character));
}
