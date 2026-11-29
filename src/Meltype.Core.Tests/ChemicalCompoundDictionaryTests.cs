// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 rankoi

using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;

namespace Meltype.Tests;

internal static class ChemicalCompoundDictionaryTests
{
    [Test]
    public static void Catalog_ContainsReportedNamesAndUnqualifiedValences()
    {
        var cases = new (string Reading, string Candidate)[]
        {
            ("えんかなとりうむ", "NaCl (FW=58.44)"), ("べんぜん", "C₆H₆ (MW=78.114)"),
            ("さくさんかるしうむ", "(CH₃COO)₂Ca (FW=158.166)"), ("さんかどう", "CuO (FW=79.545)"),
            ("さんかどう", "Cu₂O (FW=143.091)"), ("さんかどう2", "CuO (FW=79.545)"),
            ("さくさんなとりうむ", "CH₃COONa (FW=82.034)"), ("さくさん", "CH₃COOH"),
            ("えんかすいぎん", "Hg₂Cl₂ (FW=472.08)"), ("あえんか", "ZnO (FW=81.379)"),
            ("さくさんめちる", "CH₃COOCH₃ (MW=74.079)"),
        };
        foreach (var (reading, expected) in cases)
            Assert.True(ChemicalNameCatalog.Lookup(reading).Contains(expected), $"{reading} → {expected}: {string.Join(", ", ChemicalNameCatalog.Lookup(reading))}");
    }

    [Test]
    public static void ChemicalFormula_UsesSharedElementWeights()
    {
        Assert.True(ChemicalFormula.TryCalculateMass("CuO", new AtomicWeights(null), out var mass), "元素辞書から質量を計算する");
        Assert.Equal(79.545m, mass);
    }

    [Test]
    public static void ChemicalFormulaUtility_AddsFormulaCandidatesToConversion()
    {
        var session = new TestSession(() => new Settings { LiveConversion = false });
        var result = SessionFacadeTests.Type(session, "sannkadou ")[^1].View;
        Assert.True(result?.Candidates.Contains("CuO (FW=79.545)") == true && result.Candidates.Contains("Cu₂O (FW=143.091)"),
            "通常の変換候補を保ったまま、辞書にある酸化銅の式と式量を追加する");
    }
}
