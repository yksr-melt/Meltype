// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Dictionary;
using Meltype.Libraries.Chars;

namespace Meltype.Composition;

/// <summary>書き間違いの提案と修正、利用者が直した判定の記録。</summary>
internal static class CompositionSpelling
{
    internal static (int Start, int End, Misspelling Misspelling)? FindMisspelling(CompositionInput input, CompositionEnv env) =>
        env.Services.Misspellings is { } dictionary ? TypedText.TypedOf(input.Text.Unsettled(), env).FindMisspelling(dictionary) : null;

    /// <summary>書き間違い typo を直した入力。</summary>
    internal static CompositionInput FixMisspelling(CompositionInput input, CompositionEnv env, (int Start, int End, Misspelling Misspelling) typo)
    {
        Diagnostics.Log.Decision($"もしかして: {Diagnostics.Log.Text(typo.Misspelling.Wrong, env.Settings.LogTypedText)}→{Diagnostics.Log.Text(typo.Misspelling.Right, env.Settings.LogTypedText)}に直しました。");
        return input with { Text = input.Text.ReplaceReading(env, typo.Start, typo.End, typo.Misspelling.Right) };
    }

    /// <summary>「もしかして」の案内。変換ボックスの、打った文字のすぐ下に出す (書き間違いが無ければ null)。</summary>
    internal static string? MisspellingSuggestion(CompositionInput input, CompositionEnv env) => FindMisspelling(input, env) is { } typo ? $"もしかして: {typo.Misspelling.Right}　<Tab>で修正" : null;
}
