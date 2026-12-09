// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

public static class LatexSupportTests
{
    [Fact]
    public static void LatexCommands_AreProtectedFromRomajiConversionWithoutBreakingWindowsPaths()
    {
        // \sin・\to・\in・\mu・\alpha・\section* はローマ字に誤変換されず原文のまま確定する
        foreach (var cmd in new[] { @"\sin", @"\to", @"\in", @"\mu", @"\alpha", @"\section*" })
        {
            var k = new Keyboard { LatexSupport = true };
            k.Type(cmd + "\n");
            Assert.Equal(cmd, k.Host.Document);

            var sp = new Keyboard { LatexSupport = true };
            sp.Type(cmd + " ");
            Assert.Equal(cmd + " ", sp.Host.Document);
        }

        // \section* の後ろに続く日本語は通常どおり日本語入力できる
        var mixed = new Keyboard { LatexSupport = true };
        mixed.Type(@"\section* nihongo" + "\n");
        Assert.Equal(@"\section* にほんご", mixed.Host.Document);

        // Windows パスと相対パス断片 (foo\bar) には干渉しない
        var winPath = ProtectedSpanScanner.Scan(@"C:\Users\name");
        Assert.Single(winPath);
        Assert.Equal(ProtectedKind.WindowsPath, winPath[0].Kind);

        var uncPath = ProtectedSpanScanner.Scan(@"\\server\share");
        Assert.Single(uncPath);
        Assert.Equal(ProtectedKind.WindowsPath, uncPath[0].Kind);

        Assert.Empty(ProtectedSpanScanner.Scan(@"foo\bar"));
    }

    [Fact]
    public static void InlineAndDisplayMath_SwitchesToEnglishUntilClosingDollarWithoutBreakingPrices()
    {
        // インライン数式 $x + y = z$ は英数で通り、閉じ $ の直後から日本語へ戻る
        var inline = new Keyboard { LatexSupport = true };
        inline.Type("$x + y = z$desu\n");
        Assert.Equal("$x + y = z$です", inline.Host.Document);

        // ディスプレイ数式 $$E = mc^2$$ も同様
        var display = new Keyboard { LatexSupport = true };
        display.Type("$$E = mc^2$$desu\n");
        Assert.Equal("$$E = mc^2$$です", display.Host.Document);

        // 価格表記 ($100・$9.99) や空白直後の $ やエスケープ \$ では数式モードにしない
        Assert.False(LineContext.IsInLatexMath("値段は$100"));
        Assert.False(LineContext.IsInLatexMath("値段は$9.99 "));
        Assert.False(LineContext.IsInLatexMath("Chri$tian "));
        Assert.False(LineContext.IsInLatexMath("これは $ "));
        Assert.False(LineContext.IsInLatexMath(@"\$x + "));
        Assert.True(LineContext.IsInLatexMath("$1 + "));
        Assert.True(LineContext.IsInLatexMath("式は$", 'x'));
        Assert.False(LineContext.IsInLatexMath("値段は$", '1'));
    }

    [Fact]
    public static void LatexSymbolConversion_ConvertsOnConvertKeyWhileKeepingEnterAndSpaceLiteral()
    {
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history) { LatexSupport = true };
        k.Type(@"\alpha");
        k.Press(VirtualKeys.Convert);
        Assert.Equal(["α", @"\alpha"], k.Host.View!.Candidates);
        k.Press(VirtualKeys.Return);
        Assert.Equal("α", k.Host.Document);
        Assert.Null(history.Get(@"\alpha"));

        // 大文字・小文字を区別し、演算子や矢印も変換できる
        foreach (var (cmd, expected) in new[]
        {
            (@"\delta", "δ"),
            (@"\Delta", "Δ"),
            (@"\sigma", "σ"),
            (@"\Sigma", "Σ"),
            (@"\sum", "∑"),
            (@"\neq", "≠"),
            (@"\le", "≤"),
            (@"\to", "→"),
            (@"\Rightarrow", "⇒"),
            (@"\infty", "∞"),
        })
        {
            var sym = new Keyboard { LatexSupport = true };
            sym.Type(cmd);
            sym.Press(VirtualKeys.Convert);
            Assert.Equal(expected, sym.Host.View!.Candidates[0]);
            Assert.Contains(cmd, sym.Host.View.Candidates);
        }
    }

    [Fact]
    public static void LatexSupport_DefaultsToOffAndDisablesProtectionMathAndSymbolConversion()
    {
        // 既定 OFF では \aiu は LaTeX コマンドとして保護されず、ローマ字として変換される
        var cmd = new Keyboard();
        Assert.False(cmd.LatexSupport);
        cmd.Type(@"\aiu" + "\n");
        Assert.NotEqual(@"\aiu", cmd.Host.Document);
        Assert.Contains("いう", cmd.Host.Document);

        // 既定 OFF では未閉じ数式 ($x + ) の中でも数式モードの英数パススルーにならない
        var math = new Keyboard();
        math.Host.PrecedingText = "$x + ";
        math.Type("nihongo\n");
        Assert.Equal("にほんご", math.Host.Document);

        // 既定 OFF では \alpha を変換キーで押しても Unicode 記号 α にならない
        var sym = new Keyboard();
        sym.Type(@"\alpha");
        sym.Press(VirtualKeys.Convert);
        Assert.DoesNotContain("α", sym.Host.View!.Candidates);
    }
}
