// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meltype.Composition;
using Meltype.Ime;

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

    /// <summary>ミドルウェアは 1 つのインスタンスをすべての入力欄で共有するので、状態は ImeSessionState.Features (ミドルウェアごとの状態の型) に置く。</summary>
    [Fact]
    public static void Middlewares_HaveNoFields()
    {
        var middlewares = typeof(ImeSession).Assembly.GetTypes().Where(IsMiddleware).ToList();
        Assert.NotEmpty(middlewares);
        foreach (var type in middlewares)
        {
            var fields = type.GetFields(Declared).Where(f => !f.IsLiteral && f.GetCustomAttribute<CompilerGeneratedAttribute>() is null && !f.Name.Contains('<', StringComparison.Ordinal)).Select(f => f.Name).ToList();
            Assert.True(fields.Count == 0, $"{type.Name} のフィールド (状態はミドルウェアの状態の型に置く): {string.Join(", ", fields)}");
        }
    }

    private static bool IsMiddleware(Type type) =>
        !type.IsAbstract && type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISessionMiddleware<>));

    /// <summary>ミドルウェアの状態の型 (SessionMiddleware の TState)。</summary>
    private static IEnumerable<Type> MiddlewareStates() =>
        typeof(ImeSession).Assembly.GetTypes().Where(IsMiddleware).Select(StateOf).Distinct();

    private static Type StateOf(Type type)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(SessionMiddleware<,>)) return t.GetGenericArguments()[0];
        throw new InvalidOperationException($"{type.Name} は SessionMiddleware を継承していない");
    }

    [Fact]
    public static void States_AreDataOnly()
    {
        foreach (var type in new[] { typeof(CompositionState), typeof(CompositionInput), typeof(CompositionTextState), typeof(ImeSessionState) }.Concat(MiddlewareStates()))
        {
            var methods = type.GetMethods(Declared).Where(m => !m.IsSpecialName && m.GetCustomAttribute<CompilerGeneratedAttribute>() is null).Select(m => m.Name).ToList();
            Assert.True(methods.Count == 0, $"{type.Name} の関数 (処理は CompositionController・TextEdits・TextComposer・TextSegments・CompositionOutput・ImeSession に置く): {string.Join(", ", methods)}");
        }
    }
}
