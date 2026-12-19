// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Meltype.Tests;

/// <summary>
/// static なフィールドからたどれるオブジェクト (プロセスで共有する状態) は書き換えられない。
/// テストは並列に動くので、書き換えられる共有の状態があると、テストどうしが取り合って時々落ちる。
/// </summary>
public static class SharedStateTests
{
    // 書き換えるが共有してよい static (Field が null なら型の static すべて)。
    // Log: プロセスのログ。どこからでも書くので共有し、テストは Log.Capture で自分のログだけを読む。
    // Settings.AppCopies・TextReadings.Caches: 控え。外れても作り直すだけで、結果は同じ。
    // GitHubIssueTitles.Client: HttpClient は並列に使え、プロセスで 1 つを共有する (作るたびに接続を作り直さない)
    // LinuxGameWindow: X の前面のウィンドウ。プロセスで 1 つの見張りのスレッドが書く。C API からだけ呼び、テストは呼ばない
    private static readonly ImmutableArray<(Type Type, string? Field)> Allowed =
    [
        (typeof(Diagnostics.Log), null),
        (typeof(Ime.LinuxGameWindow), null),
        (typeof(Config.Settings), "AppCopies"),
        (typeof(Conversion.TextReadings), "Caches"),
        (typeof(Conversion.Utility.GitHubIssueTitles), "Client"),
    ];

    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    [Fact]
    public static void StaticState_CannotBeModified()
    {
        var walker = new Walker();
        foreach (var assembly in new[] { typeof(Diagnostics.Log).Assembly, typeof(TypingHarness).Assembly, typeof(SharedStateTests).Assembly })
            foreach (var type in assembly.GetTypes())
            {
                if (type.ContainsGenericParameters || Allowed.Contains((type, null)) || Generated(type)) continue;
                foreach (var field in type.GetFields(Static))
                {
                    if (field.IsLiteral || Allowed.Contains((type, field.Name))) continue;
                    var path = $"{type.FullName}::{field.Name}";
                    if (!field.IsInitOnly) walker.Problems.Add($"{path}: readonly でない static なフィールド");
                    walker.Walk(field.GetValue(null), path);
                }
            }
        Assert.True(walker.Problems.Count == 0, string.Join("\n", walker.Problems.Order(StringComparer.Ordinal)));
        Assert.True(Allowed.All(a => a.Field is null || a.Type.GetField(a.Field, Static) is not null), "許したフィールドが無くなった");
    }

    // 生成したコード (Mozc の Protocol Buffers・JSON と正規表現のソース生成・ラムダの入れ物) の static は、生成元のライブラリが並列に使える形で作る
    private static bool Generated(Type type) =>
        type.IsDefined(typeof(CompilerGeneratedAttribute)) || type.Namespace is { } ns && (ns == "Mozc" || ns.StartsWith("Mozc.", StringComparison.Ordinal) || ns.StartsWith("System.Text.RegularExpressions.Generated", StringComparison.Ordinal)) ||
        typeof(System.Text.Json.Serialization.JsonSerializerContext).IsAssignableFrom(type);

    private sealed class Walker
    {
        private readonly HashSet<object> _seen = new(ReferenceEqualityComparer.Instance);

        public List<string> Problems { get; } = [];

        public void Walk(object? value, string path)
        {
            if (value is null || value is string || value is Type || value is Delegate { Target: null }) return;
            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || !type.IsValueType && !_seen.Add(value)) return;
            switch (value)
            {
                case Delegate d:
                    // 捕まえた変数 (コンパイラーが作るクラスのフィールド) が指すもの
                    Walk(d.Target, path + ".Target");
                    return;
                case Array:
                    Problems.Add($"{path}: 配列 ({type.Name})。ImmutableArray などにする");
                    return;
            }
            if (Ours(type) && value is not System.Text.Json.Serialization.JsonSerializerContext)
            {
                for (var t = type; t is not null && Ours(t); t = t.BaseType)
                    foreach (var field in t.GetFields(Instance))
                    {
                        // 値型のフィールドは、readonly なフィールドに入っていれば書き換えられない (コピーを書き換える)
                        if (!type.IsValueType && !field.IsInitOnly && !t.IsDefined(typeof(CompilerGeneratedAttribute)))
                            Problems.Add($"{path}: {t.Name}.{field.Name} が readonly でない");
                        Walk(field.GetValue(value), path + "." + field.Name);
                    }
                return;
            }
            if (IsImmutableCollection(type))
            {
                foreach (var item in (IEnumerable)value) Walk(item, path + "[]");
                return;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Lazy<>))
            {
                // 作っていない値も作って見る (ほかのテストが先に作ったかで、見る範囲が変わらないように)。
                // 作れない値 (Windows の API を呼ぶものを Linux で作るなど) は、その OS では使わないので見ない
                object? created;
                try { created = type.GetProperty(nameof(Lazy<>.Value))!.GetValue(value); }
                catch (TargetInvocationException) { return; }
                Walk(created, path + ".Value");
                return;
            }
            // .NET の値型 (ValueTuple・KeyValuePair・FrozenSet の AlternateLookup など) は、readonly なフィールドに入っていれば書き換えられないので、中身だけを見る
            if (type.IsValueType)
            {
                foreach (var field in type.GetFields(Instance)) Walk(field.GetValue(value), path + "." + field.Name);
                return;
            }
            // フィールドの無いオブジェクト (lock に使う object・.NET の中のラムダの入れ物) は書き換えられない
            if (!HasFields(type)) return;
            // 中身を書き換えられないか、並列に使える .NET の型 (正規表現・JSON のソース生成など)。
            // JsonSerializerOptions は、初めて使ったときから書き換えると例外になる
            if (value is System.Text.RegularExpressions.Regex or System.Globalization.CompareInfo or System.Globalization.CultureInfo { IsReadOnly: true } or System.Text.Encoding
                    or System.Text.Json.Serialization.JsonSerializerContext or System.Text.Json.JsonSerializerOptions or System.Text.Json.JsonEncodedText
                    or System.Buffers.SearchValues<char> or System.Buffers.SearchValues<string>) return;
            Problems.Add($"{path}: 書き換えられるかもしれない型 ({type.FullName})");
        }

        private static bool HasFields(Type type)
        {
            for (var t = type; t is not null; t = t.BaseType) if (t.GetFields(Instance).Length > 0) return true;
            return false;
        }

        private static bool Ours(Type type) => type.Assembly.GetName().Name!.StartsWith("Meltype", StringComparison.Ordinal);

        private static bool IsImmutableCollection(Type type)
        {
            for (var t = type; t is not null; t = t.BaseType)
            {
                var definition = t.IsGenericType ? t.GetGenericTypeDefinition() : t;
                if (definition == typeof(FrozenSet<>) || definition == typeof(FrozenDictionary<,>) || definition == typeof(ImmutableArray<>) ||
                    definition == typeof(ImmutableList<>) || definition == typeof(ImmutableHashSet<>) || definition == typeof(ImmutableDictionary<,>)) return true;
            }
            return false;
        }
    }
}
