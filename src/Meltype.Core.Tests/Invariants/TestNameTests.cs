// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Reflection;
using System.Text.RegularExpressions;

namespace Meltype.Tests;

/// <summary>
/// テストは仕様として読めるように、メソッドと Typing/Cases/ の TSV を確かめる挙動の名前にする。
/// 報告の Issue 番号は名前に入れず、メソッドの上のコメント・TSV の # の行に書く。
/// </summary>
public static partial class TestNameTests
{
    [GeneratedRegex(@"^Issue\d")]
    private static partial Regex IssueNumber();

    [Fact]
    public static void TestMethods_AreNotNamedAfterIssues()
    {
        var named = typeof(TestNameTests).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttribute<FactAttribute>() is not null && IssueNumber().IsMatch(m.Name))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}");
        Assert.Empty(named);
    }

    [Fact]
    public static void TypingCaseFiles_AreNotNamedAfterIssues()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Meltype.sln"))) root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("リポジトリ (Meltype.sln) が見つからない");
        var cases = Path.Combine(root, "src", "Meltype.Core.Tests", "Typing", "Cases");
        var named = Directory.GetFiles(cases, "*.tsv", SearchOption.AllDirectories)
            .Where(f => IssueNumber().IsMatch(Path.GetFileName(f)))
            .Select(f => Path.GetRelativePath(cases, f));
        Assert.Empty(named);
    }
}
