// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Conversion.Engines;

namespace Meltype.DevTools;

/// <summary>
/// 偽の変換エンジンの土台。文節に区切った答え (ConvertClauses) が無ければ、読み全体の答え (Convert) を 1 つの文節にして返す。
/// 偽物は、答えやすい方を書く。
/// </summary>
internal abstract class TestConverter : IKanjiConverter
{
    public virtual string? Convert(string hiragana, string? before) => null;

    public virtual IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) => null;


    public IReadOnlyList<ConversionClause>? Convert(ConversionRequest request) => Answer(request.Hiragana, request.Before);

    public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request) => Convert(request);

    /// <summary>
    /// 読み全体の答え。無ければ、英字・記号・読点の混ざった読み (githubにぷっしゅ) を、英字・記号・読点の部分はそのままの文節、かなの部分はその部分だけの答えにする
    /// (偽物は読み全体の答えしか書かないが、変換エンジンには入力全体を頼む)。どのかなの部分にも答えが無ければ null。
    /// </summary>
    private IReadOnlyList<ConversionClause>? Answer(string hiragana, string? before)
    {
        if (Whole(hiragana, before) is { } whole) return whole;
        var runs = System.Text.RegularExpressions.Regex.Matches(hiragana, "[ -~、]+|[^ -~、]+").Select(m => m.Value).ToList();
        if (runs.Count < 2) return null;
        var result = new List<ConversionClause>();
        var answered = false;
        foreach (var run in runs)
        {
            if (run[0] is >= ' ' and <= '~' or '、')
            {
                result.Add(new ConversionClause(run, run));
                continue;
            }
            var part = Whole(run, before + string.Concat(result.Select(c => c.Text)));
            answered |= part is not null;
            result.AddRange(part ?? [new ConversionClause(run, run)]);
        }
        return answered ? result : null;
    }

    private IReadOnlyList<ConversionClause>? Whole(string hiragana, string? before) =>
        ConvertClauses(hiragana, before) ?? (Convert(hiragana, before) is { } text ? [new ConversionClause(hiragana, text)] : null);
}

/// <summary>テストから変換エンジンを呼ぶ。deadline (Environment.TickCount64) を渡さなければ、答えるまで待つ。</summary>
internal static class ConverterCalls
{
    public static IReadOnlyList<ConversionClause>? ConvertClauses(this IKanjiConverter converter, string hiragana, string? before, long deadline = long.MaxValue) =>
        converter.Convert(new ConversionRequest(hiragana, before) { Deadline = deadline });

    /// <summary>文節をつなげた文字列。変換できなければ null。</summary>
    public static string? ConvertText(this IKanjiConverter converter, string hiragana, string? before, long deadline = long.MaxValue) =>
        converter.ConvertClauses(hiragana, before, deadline) is { Count: > 0 } clauses ? string.Concat(clauses.Select(c => c.Text)) : null;
}
