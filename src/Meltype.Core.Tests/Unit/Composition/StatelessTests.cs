// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meltype.Composition;
using Meltype.Ime;
using Meltype.Ime.Features;

namespace Meltype.Tests;

/// <summary>入力欄の状態は ImeHost が持つ状態のクラスだけに置き、処理の関数は状態を持たない。</summary>
public static class StatelessTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    [Fact]
    public static void Functions_HaveNoMutableStaticFields()
    {
        foreach (var type in new[] { typeof(CompositionController), typeof(TextComposer), typeof(TextSegments), typeof(TextReadings), typeof(KeyReader), typeof(TextEdits), typeof(CompositionOutput), typeof(ImeSession) })
        {
            var mutable = type.GetFields(Declared).Where(f => !f.IsInitOnly && !f.IsLiteral).Select(f => f.Name).ToList();
            Assert.True(mutable.Count == 0, $"{type.Name} の書き換えられる static フィールド (状態は CompositionState・CompositionTextState・ImeSessionState に置く): {string.Join(", ", mutable)}");
        }
    }

    /// <summary>機能の状態は ImeSessionState に置く (SessionFeatures.All の 1 つの instance を、すべての入力欄で共有する)。</summary>
    [Fact]
    public static void SessionFeatures_HaveNoFields()
    {
        foreach (var feature in SessionFeatures.All)
        {
            var fields = feature.GetType().GetFields(Declared).Where(f => !f.IsLiteral).Select(f => f.Name).ToList();
            Assert.True(fields.Count == 0, $"{feature.GetType().Name} のフィールド (状態は ImeSessionState に置く): {string.Join(", ", fields)}");
        }
    }

    [Fact]
    public static void States_AreDataOnly()
    {
        foreach (var type in new[] { typeof(CompositionState), typeof(CompositionInput), typeof(CompositionTextState), typeof(ImeSessionState), typeof(AltKeyState), typeof(SnippetState) })
        {
            var methods = type.GetMethods(Declared).Where(m => !m.IsSpecialName && m.GetCustomAttribute<CompilerGeneratedAttribute>() is null).Select(m => m.Name).ToList();
            Assert.True(methods.Count == 0, $"{type.Name} の関数 (処理は CompositionController・TextEdits・TextComposer・TextSegments・CompositionOutput・ImeSession に置く): {string.Join(", ", methods)}");
        }
    }
}
