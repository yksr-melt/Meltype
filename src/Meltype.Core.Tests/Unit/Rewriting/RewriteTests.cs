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
    public static void ProperNouns_AreNotRecasedInQuotesOrCode()
    {
        foreach (var (before, clauses, expected) in new (string, RewriteClause[], string)[]
                 {
                     ("image = \"", [E("iphone")], "iphone"),
                     ("require('", [E("iphone")], "iphone"),
                     ("`", [E("iphone")], "iphone"),                       // Markdown のインラインコード
                     ("```\nconst a = 1;\n", [E("iphone")], "iphone"),     // Markdown のコードブロック
                     ("", [E("\""), E("iphone")], "\" iphone"),             // 同じ入力の中で打った引用符
                     ("\"a\" ", [E("iphone")], "iPhone"),                  // 閉じた引用符の後
                     ("don't ", [E("iphone")], "iPhone"),                  // 語の中の '
                     ("```\ncode\n```\n", [E("iphone")], "iPhone"),       // 閉じたコードブロックの後
                     ("\"\n", [E("iphone")], "iPhone"),                    // 前の行の引用符
                     ("\"a\\\"", [E("iphone")], "iphone"),                // \" は閉じない
                     ("config = \"\"\"\nhost: ", [E("iphone")], "iphone"), // 前の行から続く複数行の文字列 (Python)
                     ("x = '''\n", [E("iphone")], "iphone"),
                     ("x = \"\"\"\nfoo\n\"\"\" ", [E("iphone")], "iPhone"),  // 閉じた複数行の文字列の後
                     ("``", [E("iphone")], "iphone"),                      // ` 2 つで開いたインラインコード
                     ("`` a ` b ", [E("iphone")], "iphone"),               // ` 1 つでは閉じない
                     ("`` a `` ", [E("iphone")], "iPhone"),                // 同じ数で閉じる
                     ("```js\n", [E("iphone")], "iphone"),                 // 言語名のあるコードブロック
                     ("marker = '\"\"\"'\nconfig = \"\"\"\nhost: ", [E("iphone")], "iphone"), // 普通の文字列の中の """ は数えない
                     ("s = \"```\" ", [E("iphone")], "iPhone"),           // 普通の文字列の中の ``` は数えない
                 })
        {
            var context = Context with { Before = () => before };
            Assert.Equal(expected, string.Join(" ", RewriteRules.Typed(clauses, context).Select(r => r.Text)), before);
        }
    }

    [Fact]
    public static void Rewritten_KeepsTheOriginalAsTheNextCandidate()
    {
        Assert.Equal("GitHub github", string.Join(" ", RewriteRules.Word("github", Context).Candidates));
        Assert.Equal("hello", string.Join(" ", RewriteRules.Word("hello", Context).Candidates));
    }
}
