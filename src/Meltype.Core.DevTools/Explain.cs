// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.DevTools;

internal static class Explain
{
    /// <summary>1 文字ずつの判定とその理由を表示する (辞書・閾値の調整用)。</summary>
    public static void Run(IEnumerable<string> words)
    {
        var engine = TestSupport.CreateEngine();
        foreach (var word in words)
        {
            for (var i = 1; i <= word.Length; i++)
            {
                var prefix = word[..i];
                var result = engine.Evaluate(new Detection.DetectionInput(prefix, prefix.Select(c => (int)char.ToUpperInvariant(c)).ToArray(), i == word.Length));
                Console.WriteLine(result.Describe(recordText: true));
                if (result.Verdict != Detection.Verdict.Undecided) break;
            }
            Console.WriteLine();
        }
    }
}
