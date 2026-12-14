// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Dictionary;
using Meltype.Libraries.Lexicon;

namespace Meltype.Tests;

public static class ChemicalCompoundDictionaryTests
{
    [Fact]
    public static void Catalog_ContainsReportedNamesAndUnqualifiedValences()
    {
        var cases = new (string Reading, string Candidate)[]
        {
            ("えんかなとりうむ", "NaCl (FW=58.44)"), ("べんぜん", "C₆H₆ (MW=78.114)"),
            ("びふぇにる", "C₆H₅-C₆H₅ (MW=154.212)"),
            ("さくさんかるしうむ", "(CH₃COO)₂Ca (FW=158.166)"), ("さんかどう", "CuO (FW=79.545)"),
            ("さんかどう", "Cu₂O (FW=143.091)"), ("さんかどう2", "CuO (FW=79.545)"),
            ("さくさんなとりうむ", "CH₃COONa (FW=82.034)"), ("さくさん", "CH₃COOH"),
            ("えんかすいぎん", "Hg₂Cl₂ (FW=472.08)"), ("あえんか", "ZnO (FW=81.379)"),
            ("さくさんめちる", "CH₃COOCH₃ (MW=74.079)"),
            ("あしょうさん", "HNO₂ (MW=47.013)"),
            ("あしょうさんあんもにうむ", "NH₄NO₂ (FW=64.044)"),
            ("あしょうさんなとりうむ", "NaNO₂ (FW=68.995)"),
            ("あしょうさんかりうむ", "KNO₂ (FW=85.103)"),
            ("あしょうさんかるしうむ", "Ca(NO₂)₂ (FW=132.088)"),
            ("あしょうさんぎん", "AgNO₂ (FW=153.875)"),
            ("あしょうさんばりうむ", "Ba(NO₂)₂ (FW=229.34)"),
            ("やきせっこう", "CaSO₄·½H₂O (FW=145.1415)"),
            ("かるべん", ":CH₂ (MW=14.027)"),
        };
        foreach (var (reading, expected) in cases)
            Assert.True(ChemicalNameCatalog.Lookup(reading).Contains(expected), $"{reading} → {expected}: {string.Join(", ", ChemicalNameCatalog.Lookup(reading))}");
    }

    [Fact]
    public static void Catalog_ReadingsMatchCorrectedNames()
    {
        // 名前と読みが食い違っていた行。正しい読みで引き、誤った読みでは引かない。
        Assert.True(ChemicalNameCatalog.Lookup("1へきせん").Contains("CH₂=CH(CH₂)₃CH₃"), "1-ヘキセン");
        Assert.True(ChemicalNameCatalog.Lookup("1へきしん").Contains("CH≡C(CH₂)₃CH₃"), "1-ヘキシン");
        Assert.True(ChemicalNameCatalog.Lookup("しくろおくてん").Contains("C₈H₁₄"), "シクロオクテン");
        Assert.True(ChemicalNameCatalog.Lookup("しくろぺんてん").Contains("C₅H₈"), "シクロペンテン");
        Assert.True(ChemicalNameCatalog.Lookup("1へきてん").Count == 0, "1-ヘキテンは実在しない名前");
        Assert.True(ChemicalNameCatalog.Lookup("しくろおくたんせん").Count == 0, "シクロオクタンエンは実在しない名前");
    }

    [Fact]
    public static void Catalog_AllMassEntriesHaveCalculableFormulas()
    {
        var invalid = DictionarySource.DataLines(DictionarySource.ReadEmbedded("chemical-compounds.txt"))
            .Select(line => line.Split('\t'))
            .Where(fields => fields.Length == 5 && (fields[3] is "MW" or "FW") && !ChemicalFormula.TryCalculateMass(fields[2].Replace('・', '·'), out _))
            .Select(fields => $"{fields[0]} / {fields[1]} / {fields[2]} ({fields[3]})")
            .ToArray();
        Assert.True(invalid.Length == 0, $"質量を計算できない辞書行: {string.Join("; ", invalid)}");
    }

    [Fact]
    public static void Catalog_HydrateNumberSpellingsResolveToTheSameSingleEntry()
    {
        var numeric = ChemicalNameCatalog.Lookup("たんさんなとりうむ7すいわぶつ");
        var spoken = ChemicalNameCatalog.Lookup("たんさんなとりうむななすいわぶつ");
        Assert.True(numeric.Contains("Na₂CO₃·7H₂O (FW=232.093)"), "数字で入力した水和数を引く");
        Assert.True(spoken.Contains("Na₂CO₃·7H₂O (FW=232.093)"), "水和数の日本語読みも同じ候補を引く");
        Assert.True(ChemicalNameCatalog.Lookup("たんさんなとりうむ2すいわぶつ").Count == 0, "出典で確認できない二水和物は出さない");
        Assert.True(ChemicalNameCatalog.Lookup("りゅうさんどう1すいわぶつ").Contains("CuSO₄·H₂O (FW=177.617)"), "数字で入力した水和数を引く");
        Assert.True(ChemicalNameCatalog.Lookup("りゅうさんどういちすいわぶつ").Contains("CuSO₄·H₂O (FW=177.617)"), "水和数の日本語読みも同じ候補を引く");
        Assert.True(ChemicalNameCatalog.Lookup("りゅうさんどう25すいわぶつ").Contains("CuSO₄·5H₂O (FW=249.677)"), "水和物でも価数を数字で打てる");
        Assert.True(ChemicalNameCatalog.Lookup("りゅうさんどう2ごすいわぶつ").Contains("CuSO₄·5H₂O (FW=249.677)"), "水和物でも価数と水和数を読みで打てる");
        Assert.True(ChemicalNameCatalog.Lookup("へきさしあのてつ2さんかりうむ3すいわぶつ").Contains("K₄[Fe(CN)₆]·3H₂O (FW=422.39)"), "水和物でも価数は数字で書く");
        Assert.True(ChemicalNameCatalog.Lookup("りゅうさんてつ27すいわぶつ").Contains("FeSO₄·7H₂O (FW=278.006)"), "価数と水和数が続く数字でも引ける");
        Assert.True(ChemicalNameCatalog.Lookup("りゅうさんてつに7すいわぶつ").Contains("FeSO₄·7H₂O (FW=278.006)"), "価数だけを読みで打っても引ける");
        Assert.True(ChemicalNameCatalog.Lookup("りゅうさんてつななすいわぶつ").Contains("FeSO₄·7H₂O (FW=278.006)"), "価数を省いて水和数だけ読みで打っても引ける");
        Assert.True(ChemicalNameCatalog.Lookup("へきさしあのてつにさんかりうむ3すいわぶつ").Contains("K₄[Fe(CN)₆]·3H₂O (FW=422.39)"), "錯イオンの価数も読みで打てる");
    }

    [Fact]
    public static void Catalog_ValenceSpellingsResolveToTheSameEntries()
    {
        Assert.True(ChemicalNameCatalog.Lookup("さんかどう2").Contains("CuO (FW=79.545)"), "数字の価数を引く");
        Assert.True(ChemicalNameCatalog.Lookup("さんかどうに").Contains("CuO (FW=79.545)"), "読みの価数も引く");
        Assert.True(ChemicalNameCatalog.Lookup("さんかどうに").Contains("Cu₂O (FW=143.091)") == false, "二価の読みで一価の候補は出さない");
        Assert.True(ChemicalNameCatalog.Lookup("えんかてつさん").Contains("FeCl₃ (FW=162.195)"), "化合物でも読みの価数を引く");
        Assert.True(ChemicalNameCatalog.Lookup("りゅうさんてつに").Contains("FeSO₄ (FW=151.901)"), "化合物の読みの価数を引く");
        Assert.True(ChemicalNameCatalog.Lookup("さんかてつ23").Contains("Fe₃O₄ (FW=231.531)"), "混合原子価も数字で引く");
        Assert.True(ChemicalNameCatalog.Lookup("さんかてつにさん").Contains("Fe₃O₄ (FW=231.531)"), "混合原子価も読みで引く");
    }

    [Fact]
    public static void Catalog_UnqualifiedIonReadingsIncludeAllValences()
    {
        var copper = ChemicalNameCatalog.Lookup("どういおん");
        Assert.True(copper.Contains("Cu⁺") && copper.Contains("Cu²⁺"), "価数を省いた銅イオン読みでは両方の価数を出す");
        Assert.True(ChemicalNameCatalog.Lookup("どう1いおん").Contains("Cu⁺"), "数字の価数指定を引く");
        Assert.True(ChemicalNameCatalog.Lookup("どういちいおん").Contains("Cu⁺"), "読みの価数指定も引く");
        Assert.True(ChemicalNameCatalog.Lookup("どうにいおん").Contains("Cu²⁺"), "二価の読みの候補を出す");

        var ferrocyanides = ChemicalNameCatalog.Lookup("へきさしあのてつさんいおん");
        Assert.True(ferrocyanides.Contains("[Fe(CN)₆]⁴⁻") && ferrocyanides.Contains("[Fe(CN)₆]³⁻"), "価数を省いた錯イオン読みでは両方の価数を出す");
        Assert.True(ChemicalNameCatalog.Lookup("へきさしあのてつにさんいおん").Contains("[Fe(CN)₆]⁴⁻"), "錯イオンでも読みの価数指定を引く");
    }
}
