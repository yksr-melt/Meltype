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
    /// 読み全体の答え。無ければ、英数字の混ざった読み (githubにぷっしゅ) を、英数字の部分はそのままの文節、かなの部分はその部分だけの答えにする
    /// (偽物はかなの読みの答えしか書かないが、変換エンジンには前の英数字の語を読みに付けて頼む)。どのかなの部分にも答えが無ければ null。
    /// </summary>
    private IReadOnlyList<ConversionClause>? Answer(string hiragana, string? before)
    {
        if (Whole(hiragana, before) is { } whole) return whole;
        var runs = System.Text.RegularExpressions.Regex.Matches(hiragana, "[A-Za-z0-9]+|[^A-Za-z0-9]+").Select(m => m.Value).ToList();
        if (runs.Count < 2) return null;
        var result = new List<ConversionClause>();
        var answered = false;
        foreach (var run in runs)
        {
            if (char.IsAsciiLetterOrDigit(run[0]))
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

/// <summary>
/// 変換エンジン inner の答えの文節に、文節の読みの候補の一覧 more を持たせる (more が空ならその文節は inner の候補のまま)。
/// inner が答えない読みも、more に候補があれば、かなのままの 1 文節に候補を持たせて答える。
/// </summary>
internal sealed class MoreCandidatesConverter(IKanjiConverter inner, Func<string, IReadOnlyList<string>> more) : IKanjiConverter
{
    public IReadOnlyList<ConversionClause>? Convert(ConversionRequest request) => With(request, inner.Convert(request));

    public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request) => With(request, inner.Cached(request));

    public event Action? ResultReady
    {
        add => inner.ResultReady += value;
        remove => inner.ResultReady -= value;
    }

    private List<ConversionClause>? With(ConversionRequest request, IReadOnlyList<ConversionClause>? answer) =>
        answer?.Select(c => more(c.Reading) is { Count: > 0 } found ? c with { Candidates = found } : c).ToList()
        ?? (more(request.Hiragana) is { Count: > 0 } only ? [new ConversionClause(request.Hiragana, request.Hiragana) { Candidates = only }] : null);
}

/// <summary>テストから変換エンジンを呼ぶ。deadline を渡さなければ、答えるまで待つ。</summary>
internal static class ConverterCalls
{
    public static IReadOnlyList<ConversionClause>? ConvertClauses(this IKanjiConverter converter, string hiragana, string? before, Deadline? deadline = null) =>
        converter.Convert(new ConversionRequest(hiragana, before) { Deadline = deadline ?? Deadline.Unbounded });

    /// <summary>文節をつなげた文字列。変換できなければ null。</summary>
    public static string? ConvertText(this IKanjiConverter converter, string hiragana, string? before, Deadline? deadline = null) =>
        converter.ConvertClauses(hiragana, before, deadline) is { Count: > 0 } clauses ? string.Concat(clauses.Select(c => c.Text)) : null;
}
