// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Rewriting;

namespace Meltype.Tests;

/// <summary>書き換えの規則 (<see cref="RewriteRules"/>) の表。</summary>
public static class RewriteTests
{
    private static readonly TypedContext Context = new(word => word switch { "github" => "GitHub", "iphone" => "iPhone", _ => null });

    private static RewriteClause E(string text) => new(RewriteClauseKind.English, text);

    private static RewriteClause J(string text) => new(RewriteClauseKind.Japanese, text);

    private static RewriteClause P(string text) => new(RewriteClauseKind.Protected, text);

    [Fact]
    public static void ProperNouns_AreRecasedOnlyInEnglishClauses()
    {
        foreach (var (clauses, expected) in new (RewriteClause[], string[])[]
                 {
                     ([E("github")], ["GitHub"]),
                     ([E("hello")], ["hello"]),
                     ([J("github"), P("github")], ["github", "github"]),
                     ([J("kyouha"), E("github"), J("ni")], ["kyouha", "GitHub", "ni"]),
                     ([E("github"), E("."), E("com")], ["github", ".", "com"]), // ドメイン
                     ([E("google"), E("."), E("github")], ["google", ".", "github"]),
                     ([E("github"), E("."), J("desu")], ["github", ".", "desu"]), // 打った文字で見る
                     ([E("github"), E(".")], ["GitHub", "."]), // 文末
                     ([E("github"), E("."), E(".")], ["GitHub", ".", "."]),
                     ([E("."), E("github")], [".", "GitHub"]),
                     ([E("github"), E(","), E("iphone")], ["GitHub", ",", "iPhone"]),
                 })
        {
            Assert.Equal(string.Join(" ", expected), string.Join(" ", RewriteRules.Typed(clauses, Context).Select(r => r.Text)));
        }
    }

    [Fact]
    public static void ProperNouns_AreNotRecasedWhereQuoted()
    {
        // Quoted には、同じ入力の中で語より前に打った文字を渡す
        var context = Context with { Quoted = typed => typed.EndsWith('"') };
        Assert.Equal("\" iphone", string.Join(" ", RewriteRules.Typed([E("\""), E("iphone")], context).Select(r => r.Text)));
        Assert.Equal("iPhone", string.Join(" ", RewriteRules.Typed([E("iphone")], context).Select(r => r.Text)));
    }

    [Fact]
    public static void Rewritten_KeepsTheOriginalAsTheNextCandidate()
    {
        Assert.Equal("GitHub github", string.Join(" ", RewriteRules.Word("github", Context).Candidates));
        Assert.Equal("hello", string.Join(" ", RewriteRules.Word("hello", Context).Candidates));
    }
}
