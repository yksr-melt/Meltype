// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Input;
using Meltype.Learning;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

public static class LatexSupportTests
{
    [Fact]
    public static void LatexCommands_AreProtectedFromRomajiConversionWithoutBreakingWindowsPaths()
    {
        // \sin・\to・\in・\mu・\nu・\alpha・\section* はローマ字に誤変換されず原文のまま確定する
        foreach (var cmd in new[] { @"\sin", @"\to", @"\in", @"\mu", @"\nu", @"\alpha", @"\section*" })
        {
            var k = new Keyboard();
            k.Type(cmd + "\n");
            Assert.Equal(cmd, k.Host.Document);

            var sp = new Keyboard();
            sp.Type(cmd + " ");
            Assert.Equal(cmd + " ", sp.Host.Document);
        }

        // \section* の後ろに続く日本語は通常どおり日本語入力できる
        var mixed = new Keyboard();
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
    public static void LatexSymbolConversion_ConvertsOnConvertKeyWhileKeepingEnterAndSpaceLiteral()
    {
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history);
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
            var sym = new Keyboard();
            sym.Type(cmd);
            sym.Press(VirtualKeys.Convert);
            Assert.Equal(expected, sym.Host.View!.Candidates[0]);
            Assert.Contains(cmd, sym.Host.View.Candidates);
        }
    }
}
