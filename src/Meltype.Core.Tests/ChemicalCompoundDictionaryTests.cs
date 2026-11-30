// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;
using Meltype.Engine;

namespace Meltype.Tests;

internal static class ChemicalCompoundDictionaryTests
{
    [Test]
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
        };
        foreach (var (reading, expected) in cases)
            Assert.True(ChemicalNameCatalog.Lookup(reading).Contains(expected), $"{reading} → {expected}: {string.Join(", ", ChemicalNameCatalog.Lookup(reading))}");
    }

    [Test]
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
