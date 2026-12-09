// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Engine;

/// <summary>
/// Mozc と Zenzai を組み合わせた、全 OS で使う変換エンジン (#1740)。
/// Zenzai が使えればその答えを Mozc の文節に当てはめ、使えなければ Mozc で変換する。Mozc が使えなければ変換しない (かなのまま)。
/// 組み立ては Ime の MeltypeRuntime.CreateConverter。
/// </summary>
internal sealed class HybridConverter(MozcConverter mozc, Func<ZenzaiConverter?>? zenzai = null)
    : IKanjiConverter
{
    private ZenzaiConverter? _subscribedZenzai;
    private Action? _zenzaiReady;

    /// <summary>Mozc のヘルパーがあるか (起動できるかは使ってみるまで分からない)。</summary>
    public bool MozcInstalled => mozc.IsInstalled;

    public event Action? ResultReady
    {
        add
        {
            mozc.ResultReady += value;
            _zenzaiReady += value;
        }
        remove
        {
            mozc.ResultReady -= value;
            _zenzaiReady -= value;
        }
    }

    /// <summary>Mozc のヘルパーを裏で起動しておく (最初の変換を待たせない)。</summary>
    public void WarmUp()
    {
        if (mozc.IsInstalled) mozc.WarmUp();
    }

    // ZenzaiHolder が Zenzai を作り直すので、今の Zenzai にだけつなぐ
    private void Subscribe(ZenzaiConverter z)
    {
        if (ReferenceEquals(z, _subscribedZenzai)) return;
        if (_subscribedZenzai is not null) _subscribedZenzai.ResultReady -= OnZenzaiReady;
        _subscribedZenzai = z;
        z.ResultReady += OnZenzaiReady;
    }

    private void OnZenzaiReady() => _zenzaiReady?.Invoke();

    /// <summary>
    /// 設定で Zenzai が使えるとき、その変換結果 (読み全体で 1 つの文節)。使えない・変換できなければ null (Mozc で変換する)。
    /// Zenzai の失敗 (作れない・答えない・壊れた答え) は例外にならない。続けて失敗した Zenzai は自分で諦め (GaveUp)、持ち主 (ZenzaiHolder) が止めて作り直す。
    /// </summary>
    private List<ConversionClause>? Zenzai(ConversionRequest request, bool cached)
    {
        if (Usable() is not { } z) return null;
        Subscribe(z);
        return (cached ? z.Cached(request) : z.Convert(request))?.Select(c => c with { Zenzai = true }).ToList();
    }

    private ZenzaiConverter? Usable() => zenzai?.Invoke() is { IsAvailable: true } z ? z : null;

    /// <summary>
    /// Zenzai の答え (answer) を、Mozc の文節ごとの候補を 1 つずつ選んでつなげて作れるか (前の文脈なし)。Mozc が答えなかったら null。
    /// ヘルパーが答えるまで待つので、入力スレッドでは呼ばない (Ime の MeltypeRuntime.ForgetZenzaiHallucinations が裏のスレッドで呼ぶ)。
    /// </summary>
    public bool? IsBuiltFromMozcCandidatesNow(string hiragana, string answer) => mozc.IsBuiltFromCandidatesNow(hiragana, answer);

    /// <summary>
    /// Zenzai が使えれば Zenzai の結果。Mozc の結果と同じ文字列なら、そちらの文節の区切りを使う
    /// (Zenzai の結果は読み全体で 1 つの文節で、区切りを動かせないため)。
    /// 違う文字列でも、Mozc の文節ごとの候補を 1 つずつ選んでつなげると作れるなら、Mozc の文節の区切りで返す (<see cref="MozcConverter.Align"/>)。
    /// 1 つの文節のままだと、文節ごとに候補を選び直せず、前に選び直して覚えた変換 (文節の読みごと) も効かない。
    /// Mozc の候補で作れない答えは、かなと記号が読みと合うときだけ使う (<see cref="ZenzaiConverter.IsPlausible"/>・<see cref="ZenzaiConverter.KeepsSymbols"/>)。
    /// 壊れた答え (はーどうぇ → ハードウェアウェア) は使わず、表記が読みと違う語 (きずく → 気づく、あんはさうぇい → アン・ハサウェイ) は Mozc の候補にあれば使う。
    /// Mozc がユーザー辞書の語を含む候補にした文節 (しのが → 紫乃が、とった → 撮った) は、Zenzai の答えで置き換えない (Mozc のコストで選んだ登録語を優先する)。
    /// その文節を Mozc の答えのままにして Zenzai の答えを作れなければ、Mozc の結果を使う。
    /// request.Zenzai で、Zenzai の答えの使い方を選ぶ (<see cref="ZenzaiUse"/>)。
    /// </summary>
    public IReadOnlyList<ConversionClause>? Convert(ConversionRequest request) => Combine(request, mozc.ConvertWithCandidates(request), cached: false);

    public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request) => Combine(request, mozc.CachedWithCandidates(request), cached: true);

    private IReadOnlyList<ConversionClause>? Combine(ConversionRequest request, IReadOnlyList<(ConversionClause Clause, IReadOnlyList<string> Candidates)>? fromMozc, bool cached)
    {
        var mozcOnly = fromMozc?.Select(s => s.Clause with { Candidates = s.Candidates }).ToList();
        return request.Zenzai switch
        {
            ZenzaiUse.MozcOnly => mozcOnly,
            ZenzaiUse.Prefer => Zenzai(request, cached) is { Count: > 0 } z ? Choose(request.Hiragana, fromMozc, z) : mozcOnly,
            // 先に Zenzai に頼む (起動していなければ、ここで起動する)
            ZenzaiUse.Require => Zenzai(request, cached) is { Count: > 0 } z
                ? fromMozc is not null ? Choose(request.Hiragana, fromMozc, z) : null
                : Usable()?.CanAnswer(request) == true ? null : mozcOnly,
            var use => throw new InvalidOperationException($"不明な ZenzaiUse: {use}"),
        };
    }

    /// <summary><see cref="Convert"/> の、Zenzai の答え z と Mozc の結果 fromMozc から使う結果を選ぶところ。</summary>
    internal static IReadOnlyList<ConversionClause>? Choose(string hiragana, IReadOnlyList<(ConversionClause Clause, IReadOnlyList<string> Candidates)>? fromMozc,
        IReadOnlyList<ConversionClause> z)
    {
        var other = fromMozc?.Select(s => s.Clause with { Candidates = s.Candidates }).ToList();
        // Zenzai の答えと同じなら、その文節も Zenzai の答えとして印を付ける
        if (other is not null && string.Concat(other.Select(c => c.Text)) == z[0].Text) return other.Select(c => c with { Zenzai = true }).ToList();
        // Zenzai が読みをそのままカタカナにした答えは、内容のある Mozc の変換結果を置き換えない
        if (other is not null && ZenzaiConverter.IsKatakanaEcho(hiragana, z[0].Text) &&
            (fromMozc is null || MozcConverter.Align(fromMozc, z[0].Text) is null)) return other;
        // 候補は、この変換で文節と一緒に受け取ったものを使う (ヘルパーには聞き直さない)。
        // 文節の読みは Mozc が返したまま (全角の（ を ( にするなど、読み全体と少し違うことがある。Mozc だけで変換するときと同じ)
        if (fromMozc is not null && fromMozc.Any(s => s.Clause.UserWord))
        {
            var kept = fromMozc.Select(s => s.Clause.UserWord ? (s.Clause, (IReadOnlyList<string>)[s.Clause.Text]) : s).ToList();
            // 登録語の文節は登録語だけで作れるか試すが、文節の候補は Mozc の一覧のまま返す
            return MozcConverter.Align(kept, z[0].Text)?.Select((c, i) => c with { Zenzai = true, Candidates = fromMozc[i].Candidates }).ToList() ?? other;
        }
        return (fromMozc is not null ? MozcConverter.Align(fromMozc, z[0].Text)?.Select(c => c with { Zenzai = true }).ToList() : null)
            ?? (ZenzaiConverter.KeepsSymbols(hiragana, z[0].Text) && ZenzaiConverter.IsPlausible(hiragana, z[0].Text) ? z : other);
    }

    /// <summary>Mozc のユーザー辞書を words で入れ替える (<see cref="MozcConverter.SetUserDictionary"/>)。</summary>
    public bool SetUserDictionary(IReadOnlyList<(string Reading, string Word, string Pos)> words) => mozc.SetUserDictionary(words);

    /// <summary>読みの候補の一覧 (Mozc。deadline まで待つ)。</summary>
    public IReadOnlyList<string> Candidates(string reading, long deadline) => mozc.Candidates(reading, deadline);

    /// <summary>文字列 (漢字かな混じり) の読み。かなだけならそのまま (カタカナはひらがなに)。再変換とユーザー辞書の登録で使う。分からなければ null。</summary>
    public string? Reading(string text) => mozc.Reading(text);
}
