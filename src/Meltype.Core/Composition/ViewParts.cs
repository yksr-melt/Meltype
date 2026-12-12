// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Config;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>場面の表示に共通の部品: 案内の文・提案・打ったキーの表示。</summary>
internal static class ViewParts
{
    internal static string? JoinHints(params ReadOnlySpan<string?> parts)
    {
        var nonEmpty = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (!string.IsNullOrEmpty(part)) nonEmpty.Add(part);
        }
        return nonEmpty.Count == 0 ? null : string.Join(" · ", nonEmpty);
    }

    internal static string PrependContextHint(string? contextHint, string baseHint, string separator = " · ") =>
        contextHint is null ? baseHint : $"{contextHint}{separator}{baseHint}";

    /// <summary>書き間違いの修正の案内 (もしかして)。</summary>
    internal static ComposedText? Suggestion(string? suggestion) => suggestion is null ? null : ComposedText.Of(SpanKind.Japanese, suggestion);

    /// <summary>変換ボックスに出す、打ったもの (設定「打ったキーを表示」)。漢字変換前は、変換中なら文節の読み、変換していなければ確定される形 (<see cref="LiveConversion.CurrentComposed"/>) を漢字にせずに出す。</summary>
    internal static string? TypedKeys(CompositionInput input, Conversion? conversion, CompositionEnv env) => env.Settings.TypedKeys switch
    {
        TypedKeysStyle.Keys when input.Text.Options.KanaInput => input.Text.KanaKeyLabels,
        TypedKeysStyle.Keys => CompositionText.Raw(CompositionText.Read(input.Text, env)),
        // 打った記号は、打っている間の表示と同じ形にする
        TypedKeysStyle.Kana when conversion is not null => NotationRules.Show(ComposedText.Concat(conversion.ChosenClauses.Select(c => c.IsEnglish ? ComposedText.English(ConversionStart.Reading(c)) : ComposedText.Reading(ConversionStart.Reading(c)))),
            CompositionText.TypedForNotation(CompositionText.Read(input.Text, env)), input.Text.Options.Symbols, input.Text.Options.OpenQuotes).Text,
        TypedKeysStyle.Kana => CompositionText.Compose(CompositionText.Read(input.Text, env), env, final: true).Text,
        TypedKeysStyle.Off => null,
        var style => throw new InvalidOperationException($"不明な TypedKeysStyle: {style}"),
    };
}
