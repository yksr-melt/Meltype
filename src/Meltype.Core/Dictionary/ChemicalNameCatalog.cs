// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using System.Collections.Immutable;
using Meltype.Libraries.Lexicon;

namespace Meltype.Dictionary;

/// <summary>物質名一覧を読み、登録済みの化学式と質量候補だけを返す。</summary>
internal static class ChemicalNameCatalog
{
    private static readonly Lazy<FrozenDictionary<string, ImmutableArray<string>>> Entries = new(Load);

    public static ImmutableArray<string> Lookup(string reading) => Entries.Value.GetValueOrDefault(Normalize(reading), []);

    private static FrozenDictionary<string, ImmutableArray<string>> Load()
    {
        var names = new Dictionary<string, List<(string Formula, string Kind)>>(StringComparer.Ordinal);
        foreach (var line in DictionarySource.DataLines(DictionarySource.ReadEmbedded("chemical-compounds.txt")))
        {
            var fields = line.Split('\t');
            if (fields.Length != 5) throw new InvalidDataException("chemical-compounds.txt は読み・日本語名・化学式・質量種別・出典の5列が必要です。");
            var compound = (fields[2].Replace('・', '·'), fields[3]);
            foreach (var reading in ReadingVariants(Normalize(fields[0]), Normalize(fields[1]))) Add(reading, compound);
        }

        return names.ToFrozenDictionary(pair => pair.Key, pair => pair.Value.SelectMany(compound => Format(compound.Formula, compound.Kind)).Distinct(StringComparer.Ordinal).ToImmutableArray(), StringComparer.Ordinal);

        void Add(string alias, (string Formula, string Kind) compound)
        {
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

    /// <summary>
    /// 1 行の読みから、価数と水和数の書き方が違う読みを作る。辞書の読みはどちらも数字で書くので
    /// (りゅうさんてつ27すいわぶつ = 硫酸鉄(II)七水和物)、名前に書いた価数と水和数から数字の位置を探し、
    /// 数字・読み・価数を省いた形に置き換える。どの書き方でも同じ候補を引けるようにするため。
    /// </summary>
    private static IEnumerable<string> ReadingVariants(string reading, string name)
    {
        var stem = reading;
        var hydrate = HydrateOf(name);
        if (hydrate is { } foundHydrate)
        {
            var ending = foundHydrate.Digits + "すいわぶつ";
            if (!stem.EndsWith(ending, StringComparison.Ordinal))
                throw new InvalidDataException($"chemical-compounds.txt: 「{reading}」の水和数を数字で書いていません。");
            stem = stem[..^ending.Length];
        }

        var valence = ValenceOf(name);
        var before = stem;
        var after = "";
        if (valence is { } foundValence)
        {
            var index = DigitTokenIndex(stem, foundValence.Digits);
            if (index < 0)
                throw new InvalidDataException($"chemical-compounds.txt: 「{reading}」に「{name}」の価数 {foundValence.Digits} を数字で書いていません。");
            before = stem[..index];
            after = stem[(index + foundValence.Digits.Length)..];
        }

        string[] valences = valence is { } valenceValue ? [valenceValue.Digits, valenceValue.Spoken, ""] : [""];
        string[] hydrates = hydrate is { } hydrateValue ? [hydrateValue.Digits + "すいわぶつ", hydrateValue.Spoken + "すいわぶつ"] : [""];
        return valences.SelectMany(valenceForm => hydrates.Select(hydrateForm => before + valenceForm + after + hydrateForm));
    }

    /// <summary>名前の括弧に書いた価数 (I〜X) と、その読み。混合原子価は (II,III) のようにカンマで並べる。</summary>
    private static (string Digits, string Spoken)? ValenceOf(string name)
    {
        var open = name.LastIndexOf('(');
        var close = open < 0 ? -1 : name.IndexOf(')', open + 1);
        if (close < 0) return null;
        var values = new List<int>();
        foreach (var part in name[(open + 1)..close].Split(','))
        {
            if (RomanValue(part) is not { } value) return null;
            values.Add(value);
        }
        return (string.Concat(values.Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture))), string.Concat(values.Select(SpokenNumber)));
    }

    /// <summary>名前の末尾に書いた水和数 (一〜十) と、その読み。</summary>
    private static (string Digits, string Spoken)? HydrateOf(string name)
    {
        const string ending = "水和物";
        if (!name.EndsWith(ending, StringComparison.Ordinal) || name.Length <= ending.Length) return null;
        if (KanjiValue(name[^(ending.Length + 1)]) is not { } value) return null;
        // 十水和物は「じゅっすいわぶつ」と読む。
        return (value.ToString(System.Globalization.CultureInfo.InvariantCulture), value == 10 ? "じゅっ" : SpokenNumber(value));
    }

    private static int? RomanValue(string roman) => roman switch
    {
        "i" => 1,
        "ii" => 2,
        "iii" => 3,
        "iv" => 4,
        "v" => 5,
        "vi" => 6,
        "vii" => 7,
        "viii" => 8,
        "ix" => 9,
        "x" => 10,
        _ => null,
    };

    private static int? KanjiValue(char number) => number switch
    {
        '一' => 1,
        '二' => 2,
        '三' => 3,
        '四' => 4,
        '五' => 5,
        '六' => 6,
        '七' => 7,
        '八' => 8,
        '九' => 9,
        '十' => 10,
        _ => null,
    };

    private static string SpokenNumber(int value) => value switch
    {
        1 => "いち",
        2 => "に",
        3 => "さん",
        4 => "よん",
        5 => "ご",
        6 => "ろく",
        7 => "なな",
        8 => "はち",
        9 => "きゅう",
        10 => "じゅう",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>text に数字のまとまりとして 1 回だけ現れる digits の位置。0 回か 2 回以上なら -1。</summary>
    private static int DigitTokenIndex(string text, string digits)
    {
        var found = -1;
        for (var index = 0; index <= text.Length - digits.Length; index++)
        {
            if (string.CompareOrdinal(text, index, digits, 0, digits.Length) != 0) continue;
            if (index > 0 && char.IsAsciiDigit(text[index - 1])) continue;
            if (index + digits.Length < text.Length && char.IsAsciiDigit(text[index + digits.Length])) continue;
            if (found >= 0) return -1;
            found = index;
        }
        return found;
    }

    private static string Normalize(string text) => string.Concat(text.Normalize(System.Text.NormalizationForm.FormKC).Trim().ToLowerInvariant()
        .Where(character => !char.IsWhiteSpace(character))
        .Select(character => character is >= '\u30a1' and <= '\u30f6' ? (char)(character - 0x60) : character));
}
