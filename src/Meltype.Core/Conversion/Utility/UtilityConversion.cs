// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using Meltype.Config;
using Meltype.Dictionary;

namespace Meltype.Conversion.Utility;

/// <summary>
/// ユーティリティ変換 (きょう → 2026年11月10日、1+1 → 2 など)。変換を始めたとき、入力の全体が一致したときだけ候補を出す。
/// 足すときは、このファイルの隣に 1 つ実装して <see cref="UtilityConversions.All"/> に入れる。
/// </summary>
internal interface IUtilityConversion
{
    /// <summary>入力の全体が一致しなければ null。</summary>
    UtilityCandidates? Convert(UtilityInput input);

    /// <summary>
    /// 打っている間の予測の候補 (Tab で選ぶ) にも出すか。同じ入力に同じ候補を返し、外の値を取りに行かない変換 (版) だけ true にする。
    /// 予測は打つたびに作り直すので、乱数・時刻の候補 (UUID・今の時刻) は見ている間に変わり、取得 (GitHub の Issue のタイトル) は打つたびに待つ。
    /// </summary>
    bool Predictable => false;
}

/// <summary>
/// 変換を始めたときの入力。Reading は入力の全体が日本語の区間 1 つのときの読み (それ以外は null)。
/// 打った英字は Text.Raw (かな入力では物理キーの表記)。Direct は英数 (Composition の CompositionState.Direct) か。
/// </summary>
internal sealed record UtilityInput(TypedText Text, string? Reading, bool Direct, UtilityContext Context);

/// <summary>変換を始めたときの設定と、候補に使う外の値。</summary>
internal sealed record UtilityContext(
    Settings Settings,
    DateTime Now,
    Func<string?> Clipboard,
    Func<(string Title, string Artist)?> NowPlaying,
    GitHubIssueTitles? GitHubTitles,
    Func<string?> OtherTipVersion,
    string? PrecedingText,
    string? SelectionAtStart = null);

internal enum UtilityPlacement
{
    /// <summary>普通の変換の候補の後ろに足す (きょう → 今日・京 … 2026年11月10日)。</summary>
    Append,

    /// <summary>
    /// 普通の変換の候補の前に足して、最初の候補にする (ごんべんにふるとり → 誰 讎 … 言偏にふるとり)。
    /// 読みがほぼ確実にユーティリティ変換を指すが、変換エンジンの候補も使いたいとき。
    /// </summary>
    Prepend,

    /// <summary>
    /// 最初の候補と辞書の語 (ユーザー辞書・補助辞書) の後ろ、変換エンジンのほかの候補の前に足す (いう → いう・おっしゃる・申す … 言う)。
    /// 変換エンジンの候補と同じように選ぶ語 (敬語の言い換え) のとき。Append では、変換エンジンの候補の一覧 (数十件) の後ろになる。
    /// </summary>
    AfterFirst,

    /// <summary>ユーティリティの候補だけを出す。変換エンジンの候補を足さず、文節の区切りも動かさない (1+1 → 1+1・2・1+1=2)。</summary>
    Replace,
}

/// <summary>
/// ユーティリティ変換の候補。
/// Reading は Replace の文節の読み (null なら打った英字の英語の文節)。
/// </summary>
internal sealed record UtilityCandidates(IReadOnlyList<string> Candidates, UtilityPlacement Placement)
{
    private readonly IReadOnlyList<string>? _notLearned;

    public string? Reading { get; init; }

    /// <summary>候補と同じ順・件数の色見本 (#rrggbbaa)。無ければ null。</summary>
    public IReadOnlyList<string?>? Colors { get; init; }

    /// <summary>選んだら学習してよいか。時刻・設定・外の値で変わらない候補 (漢数字) だけ true にする。</summary>
    public bool Learnable { get; init; }

    /// <summary>
    /// 候補の文字と、その文字を出す書式。時刻や版番号などの候補の文字は保存せず、選んだ書式だけを覚える。
    /// 1 つの文字を複数の書式が出すことがある (10 時台の H:mm と HH:mm はどちらも 10:30)。
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<UtilityFormat>> RankingKeys { get; init; } = new Dictionary<string, IReadOnlyList<UtilityFormat>>();

    /// <summary>通常の候補の後ろに足す、書式が一定のユーティリティ変換。id と書式の名前は学習データに残るので変えない。</summary>
    public static UtilityCandidates Rankable(string id, IReadOnlyList<(string Format, string Text)> candidates) =>
        new(candidates.Select(c => c.Text).Distinct(StringComparer.Ordinal).ToList(), UtilityPlacement.Append)
        {
            RankingKeys = candidates.GroupBy(c => c.Text, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<UtilityFormat>)g.Select(c => new UtilityFormat(id, c.Format)).ToList(), StringComparer.Ordinal),
        };

    /// <summary>選んでも学習しない候補。</summary>
    public IReadOnlyList<string> NotLearned
    {
        get => _notLearned ?? (Learnable ? [] : Candidates);
        init => _notLearned = value;
    }
}

/// <summary>ユーティリティ変換の候補の書式。Id はユーティリティ変換、Format はその中の書式の名前。</summary>
internal readonly record struct UtilityFormat(string Id, string Format);

internal static class UtilityConversions
{
    /// <summary>ユーティリティ変換の一覧。いくつかが一致したら、この順に候補を並べる。</summary>
    internal static readonly ImmutableArray<IUtilityConversion> All =
    [
        new BracketConversion(),
        new RepeatedPeriodsConversion(),
        new CalculatorConversion(),
        new TimeRangeConversion(),
        new SlashDateConversion(),
        new GitHubIssueConversion(),
        new LatexSymbolConversion(),
        new FunctionConversion(),
        new TypedDateConversion(),
        new KanjiNumberConversion(),
        new StockCodeConversion(),
        new TodayConversion(),
        new RelativeDateConversion(),
        new EraConversion(),
        new YearProgressConversion(),
        new NowConversion(),
        new TimestampConversion(),
        new ClockConversion(),
        new SeasonalGreetingConversion(),
        new OmikujiConversion(),
        new TraditionalUnitConversion(),
        new PitchConversion(),
        new ElementConversion(),
        new KeigoWordConversion(),
        new CurrencyConversion(),
        new ClipboardConversion(),
        new UuidConversion(),
        new DiceConversion(),
        new VersionConversion(),
        new ChemicalFormulaConversion(),
        new RelatedTermsConversion(),
        new KanjiPartsConversion(),
    ];

    /// <summary>関数記法の変換の一覧。名前が重なったら先のものを使う。</summary>
    internal static readonly ImmutableArray<IFunctionConversion> Functions =
    [
        new ColorConversion(),
        new UuidConversion(),
        new TimestampConversion(),
        new ClipboardConversion(),
    ];

    /// <summary>打った英字の全体が関数記法 (英字の名前 + (引数)) なら、最初に解釈できた変換の、候補を作る関数。そうでなければ null。</summary>
    internal static Func<UtilityContext, IReadOnlyList<FunctionCandidate>>? Parse(string raw, Settings settings)
    {
        var trimmed = raw.Trim();
        var open = trimmed.IndexOf('(');
        if (open <= 0 || !trimmed.EndsWith(')') || !trimmed[..open].All(char.IsAsciiLetter)) return null;
        var name = trimmed[..open].ToLowerInvariant();
        var args = trimmed[(open + 1)..^1].Trim();
        return Functions.Select(c => c.Parse(name, args, settings)).FirstOrDefault(f => f is not null);
    }

    /// <summary>予測の候補にも出す変換 (<see cref="IUtilityConversion.Predictable"/>) のうち、一致したものの候補。ほかの変換は実行しない。</summary>
    internal static IEnumerable<string> Predictions(UtilityInput input) =>
        All.Where(c => c.Predictable).Select(c => c.Convert(input)).OfType<UtilityCandidates>().SelectMany(m => m.Candidates);

    /// <summary>一致したすべての変換の候補。置き方は Replace・Prepend・AfterFirst・Append の順に、一致したものの中で先のものにする。どれも一致しなければ null。</summary>
    internal static UtilityCandidates? Convert(UtilityInput input)
    {
        var matches = All.Select(c => c.Convert(input)).OfType<UtilityCandidates>().Where(m => m.Candidates.Count > 0).ToList();
        if (matches.Count == 0) return null;
        if (matches is [var only]) return WithoutDuplicates(only);
        var replace = matches.FirstOrDefault(m => m.Placement == UtilityPlacement.Replace);
        // Replace が無ければ、1 つでも Prepend なら前に足す (その読みをほぼ確実に指す変換があるので)
        var placement = replace?.Placement ?? new[] { UtilityPlacement.Prepend, UtilityPlacement.AfterFirst }.FirstOrDefault(p => matches.Any(m => m.Placement == p), UtilityPlacement.Append);
        return WithoutDuplicates(new UtilityCandidates(matches.SelectMany(m => m.Candidates).ToList(), placement)
        {
            Reading = replace?.Reading,
            NotLearned = matches.SelectMany(m => m.NotLearned).ToList(),
            RankingKeys = matches.SelectMany(m => m.RankingKeys).GroupBy(pair => pair.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<UtilityFormat>)g.SelectMany(pair => pair.Value).Distinct().ToList(), StringComparer.Ordinal),
        });
    }

    /// <summary>
    /// 同じ文字の候補を最初の 1 つにまとめる (色見本は候補と同じ位置のものを残す)。変換は形の違う書き方を並べるので、
    /// 数字の桁によって同じ文字になることがある (10/20 の {m}/{d} と {m:D2}/{d:D2})。同じ文字が並んでも見分けられないので、1 つにする。
    /// </summary>
    private static UtilityCandidates WithoutDuplicates(UtilityCandidates candidates)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var keep = candidates.Candidates.Select(seen.Add).ToList();
        if (!keep.Contains(false)) return candidates;
        return candidates with
        {
            Candidates = Kept(candidates.Candidates, keep),
            Colors = candidates.Colors is { } colors ? Kept(colors, keep) : null,
        };
    }

    private static List<T> Kept<T>(IReadOnlyList<T> items, List<bool> keep) => [.. items.Where((_, i) => keep[i])];

    internal static readonly ImmutableArray<string> WeekDays = ["日", "月", "火", "水", "木", "金", "土"];

    /// <summary>全角の数字を半角にして数にする。</summary>
    internal static int Number(string digits) =>
        int.Parse(new string(digits.Select(c => c is >= '０' and <= '９' ? (char)(c - '０' + '0') : c).ToArray()), System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>異なる呼び方を通常の候補の後ろに足す。選び続けても、変換エンジンの最初の候補を残す。</summary>
internal sealed class RelatedTermsConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input) => input.Reading switch
    {
        "じゃくしゃだんせい" => UtilityCandidates.Rankable("related-jakushadansei", [("funyaosu", "ふにゃオス")]),
        "ふにゃおす" => UtilityCandidates.Rankable("related-funyaosu", [("jakushadansei", "弱者男性")]),
        _ => null,
    };
}
