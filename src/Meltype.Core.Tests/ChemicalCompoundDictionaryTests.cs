// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Conversion.Engines;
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
        Assert.True(ChemicalNameCatalog.Lookup("へきさしあのてつ2さんかりうむ3すいわぶつ").Contains("K₄[Fe(CN)₆]·3H₂O"), "水和物でも価数は数字で書く");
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

    [Fact]
    public static void ChemicalFormulaUtility_AddsFormulaCandidatesToConversion()
    {
        TestSession NewSession() => new(() => new Settings { LiveConversion = false }, new SplitCopperOxideConverter());

        var ordinary = NewSession();
        var ordinaryView = SessionFacadeTests.Type(ordinary, "sannkadou ")[^1].View;
        Assert.True(ordinaryView?.Candidates.Contains("参加どう") == true, "同じ読みの通常候補を残す");
        ordinary.SelectCandidate(ordinaryView!.Candidates.ToList().IndexOf("参加どう"));
        Assert.Equal("参加どう", SessionFacadeTests.Type(ordinary, "\n")[0].Commits.Single().Text, "通常候補を選んで確定できる");

        var chemical = NewSession();
        var chemicalView = SessionFacadeTests.Type(chemical, "sannkadou ")[^1].View;
        Assert.True(chemicalView?.Candidates.Contains("CuO (FW=79.545)") == true && chemicalView.Candidates.Contains("Cu₂O (FW=143.091)"), "化学式を独立した候補として追加する");
        chemical.SelectCandidate(chemicalView!.Candidates.ToList().IndexOf("CuO (FW=79.545)"));
        Assert.Equal("CuO (FW=79.545)", SessionFacadeTests.Type(chemical, "\n")[0].Commits.Single().Text, "化学式候補を選んで確定できる");

        var biphenyl = NewSession();
        var biphenylView = SessionFacadeTests.Type(biphenyl, "bifeniru ")[^1].View;
        Assert.True(biphenylView?.Candidates.Contains("C₆H₅-C₆H₅ (MW=154.212)") == true, "ビフェニルの全構造から分子量を計算する");
    }

    private sealed class SplitCopperOxideConverter : TestConverter
    {
        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) => hiragana == "さんかどう"
            ? [new("さんか", "参加"), new("どう", "どう")]
            : null;
    }
}
