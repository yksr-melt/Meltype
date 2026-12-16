// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using Meltype.Conversion;
using Meltype.Composition;

namespace Meltype.Tests;

/// <summary>
/// A-PROP-01..04: 保護範囲の境界が常に正しい (非重複・サロゲートを割らない) ことと、
/// 編集して作った状態が、同じ原文を最初から打ち直した状態と一致すること (incremental == reference)。
/// </summary>
public static class ProtectionPropertyTests
{

    private static readonly ImmutableArray<string> Alphabet =
    [
        "@", "k", "u", "r", "a", "i", "d", "o", "h", "t", "p", "s", ":", "/", ".", "-", "_", "+",
        "#", "?", "=", "&", "%", "\\", "C", "U", "1", "9", "~", "n",
    ];

    [Fact]
    public static void Protection_SpansAreWellFormed()
    {
        var env = TestSupport.Env(Detection.CompositionDetector.CreateDefault());
        var random = new Random(20261005);
        for (var sequence = 0; sequence < 2000; sequence++)
        {
            CompositionTextState text = new CompositionTextState();
            var steps = random.Next(1, 24);
            for (var step = 0; step < steps; step++)
            {
                if (random.Next(0, 4) == 0 && TypedText.Of(text, env).Raw.Length > 0) text = text.RemoveLast(env);
                else text = text.Append(Alphabet[random.Next(Alphabet.Length)][0]);

                var raw = TypedText.Of(text, env).Raw;
                AssertWellFormed(raw, text.ProtectedSpans());
                if (TypedText.Of(text, env).IsProtectedRaw())
                    Assert.Equal(raw, TypedText.Of(text, env).Display(final: true), "保護範囲は原文のまま表示する");
            }
        }
    }

    private static void AssertWellFormed(string raw, IReadOnlyList<ProtectedSpan> spans)
    {
        var previousEnd = 0;
        foreach (var span in spans)
        {
            Assert.True(span.Start >= 0 && span.Length > 0 && span.End <= raw.Length, "保護区間が原文の範囲内");
            Assert.True(previousEnd <= span.Start, $"保護区間は順序どおりで重複しない: {raw}");
            // 開始・終了の両境界が UTF-16 サロゲートペアの途中でないこと。
            foreach (var boundary in new[] { span.Start, span.End })
            {
                Assert.True(boundary == 0 || boundary == raw.Length ||
                    !(char.IsHighSurrogate(raw[boundary - 1]) && char.IsLowSurrogate(raw[boundary])), "サロゲートを割らない");
            }
            previousEnd = span.End;
        }
    }

    [Fact]
    public static void Protection_ScannerBoundariesIncludeUnicodeAndAdjacentTokens()
    {
        foreach (var raw in new[]
                 {
                     "@a@b", "a@b@c", "/a@b", "@a.b@c", "@user taro@example.com", "https://a/b@c",
                     "😊@user𠮷 taro@example.com", "e\u0301 @user", "@user😊/tmp/main.ts", "𠮷https://example.com😊",
                 })
        {
            AssertWellFormed(raw, ProtectedSpanScanner.Scan(raw));
        }
    }

    [Fact]
    public static void Protection_IncrementalEqualsReference()
    {
        var env = TestSupport.Env(Detection.CompositionDetector.CreateDefault());
        var random = new Random(20261005);
        for (var sequence = 0; sequence < 2000; sequence++)
        {
            // 編集 (打つ・保護範囲内を消す) で作った状態
            CompositionTextState incremental = new CompositionTextState();
            var steps = random.Next(1, 20);
            for (var step = 0; step < steps; step++)
            {
                if (random.Next(0, 4) == 0 && TypedText.Of(incremental, env).Raw.Length > 0) incremental = incremental.RemoveLast(env);
                else incremental = incremental.Append(Alphabet[random.Next(Alphabet.Length)][0]);
            }
            var raw = TypedText.Of(incremental, env).Raw;
            // 原文から一意に決まるのは保護範囲だけ (通常の日本語は打鍵の履歴で状態が変わるため対象外)。
            if (raw.Length == 0 || !TypedText.Of(incremental, env).IsProtectedRaw()) continue;

            // 参照: 同じ原文を最初から 1 文字ずつ打ち直した状態
            CompositionTextState reference = new CompositionTextState();
            foreach (var c in raw) reference = reference.Append(c);

            Assert.Equal(TypedText.Of(reference, env).Raw, TypedText.Of(incremental, env).Raw, "原文が一致する");
            Assert.Equal(TypedText.Of(reference, env).Display(final: true), TypedText.Of(incremental, env).Display(final: true), "確定表示が一致する");
            Assert.True(incremental.ProtectedSpans().SequenceEqual(reference.ProtectedSpans()), "保護区間が一致する");
        }
    }

    [Fact]
    public static void Protection_NormalJapaneseBackspaceKeepsOneMora()
    {
        var env = TestSupport.Env(Detection.CompositionDetector.CreateDefault());
        // 普通の日本語は、保護範囲内の Backspace と違って 1 音ずつ消える。
        CompositionTextState text = new CompositionTextState();
        foreach (var c in "kyou") text = text.Append(c);
        var before = TypedText.Of(text, env).Display(final: false);
        text = text.RemoveLast(env);
        var after = TypedText.Of(text, env).Display(final: false);
        Assert.True(before != after, "1 音消える");
        Assert.True(after.Length < before.Length, "短くなる");
    }
}
