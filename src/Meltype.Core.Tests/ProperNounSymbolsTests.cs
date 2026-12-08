// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

/// <summary>数字・記号を含む固有名詞 (yachi8000・.NET) を、数字・記号の前で区切ってかなや句読点にしない (issue #1013・#2660)。</summary>
public static class ProperNounSymbolsTests
{
    [Fact]
    public static void TrigFunctionsAndJapaneseRemainDistinct()
    {
        TypingHarness.AssertCommitted(("cos", "cos"), ("sin", "しん"), ("tan", "たん"),
            ("sin(30)", "sin(30)"), ("tan(30)", "tan(30)"),
            ("sinn", "しん"), ("tann", "たん"), ("tanoshii", "たのしい"),
            ("singa", "しんが"), ("sinwo", "しんを"), ("tanga", "たんが"), ("tande", "たんで"));
    }

    [Fact]
    public static void Issue2660_ProperNounWithSymbols()
    {
        TypingHarness.AssertCommitted(
            ("imatukutteru.NETnoba-jonntte", "いまつくってる.NETのばーじょんって"), ("kore.NETde", "これ.NETで"), (".NETde", ".NETで"),
            ("korehaASP.NETde", "これはASP.NETで"), ("korehaNode.jsde", "これはNode.jsで"), ("korehaC++de", "これはC++で"),
            // 一覧に無い大文字で始まる語の前の . は句点 (次の文の頭)
            ("kyouha.GitHubde", "きょうは。GitHubで"),
            // 小文字の拡張子・ドメインは、ローマ字として読める語とまとめたまま
            ("llama.cpp", "llama.cpp"), ("hoge.io", "hoge.io"));
    }

    [Fact]
    public static void Issue1013_ProperNounWithDigits()
    {
        TypingHarness.AssertCommitted(
            ("yachi8000", "yachi8000"), ("yachi8000desu", "yachi8000です"),
            // 数字の無い固有名詞 (neovide) と同じく、文の途中でも英字
            ("korehayachi8000desu", "これはyachi8000です"),
            // 境界: 一覧に無い語 + 数字 (heisei31nenn) は今までどおり。数字が違う yachi800 は ya|chi に割れるので外している (#1873)
            ("heisei31nenn", "へいせい31ねん"));
    }

    [Fact]
    public static void Issue1013_ManualLevelKeepsKana()
    {
        // 自動判定が OFF なら、ほかの固有名詞 (neovide) と同じく英字にしない
        var k = new Keyboard { Manual = true };
        k.Type("yachi8000\n");
        Assert.Equal("やち8000", k.Host.Document, "手動では英字にしない");
    }
}
