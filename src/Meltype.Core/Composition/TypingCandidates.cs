// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors


using Meltype.Conversion;

namespace Meltype.Composition;

/// <summary>打っている間に出す文節の候補 (Android のキーボードの候補の列): 見えているライブ変換の文節に、変換エンジンの候補を足す。</summary>
internal static class TypingCandidates
{
    /// <summary>
    /// 入力中に予測の候補の後ろに並べる、最後の日本語文節の候補の変換 (<see cref="BuildTypingConversion"/>)。
    /// 表示した答え (ライブ変換の控え) だけから作るので、表示のときとタップのときで同じ変換になる。Tab で予測の候補を選んでいる間は出さない。
    /// </summary>
    internal static Conversion? TypingConversion(CompositionInput input, CompositionEnv env)
    {
        if (!env.ShowTypingCandidates || !env.LateResults || !env.Settings.LiveConversion || input.Text.Mode != DisplayMode.Auto ||
            input.Reconversion is not null || CompositionText.HasTail(input.Text) || CompositionPredictions.SelectedPrediction(input) is not null) return null;
        return TypingCandidates.BuildTypingConversion(input, env);
    }

    /// <summary>
    /// 入力中に出す、最後の日本語文節の候補の変換。表示したライブ変換の文節 (控えにある答え) をそのまま文節にするので、
    /// タップで確定する文字は表示と同じになり、変換エンジンには何も頼まない。候補は、その文節と一緒に届いた変換エンジンの候補と辞書の語。
    /// 英語や記号だけの文節は飛ばす。最後の日本語文節の答えがまだ無い (入力途中の子音・変換待ち・1 拍) 間は、前の文節に戻らず null。
    /// </summary>
    internal static Conversion? BuildTypingConversion(CompositionInput input, CompositionEnv env)
    {
        // フロントに見せるのは確定するときの形 (SessionResult.ForFront)。入力途中の子音 (k) は確定の形でも残る
        var shown = LiveConversion.AutoClauses(input.Text, env, final: true, shownOnly: true);
        if (shown.Any(c => c is TypingClause.Japanese { Pending.Length: > 0 })) return null;
        var clauses = new List<Clause>(shown.Count);
        foreach (var typing in shown)
        {
            Clause? clause = typing switch
            {
                // 変換したときの文節のまま (敬語の候補を覚えない印など) にし、最初の候補を表示の文字にする
                TypingClause.Converted { Clause: { } live } converted => live with { Built = ClauseCandidates.Distinct([converted.Text, .. live.Built]) },
                TypingClause.Converted converted => new Clause.Japanese(converted.Reading, [converted.Text]) { EngineAnswer = converted.Engine },
                TypingClause.Kana kana => new Clause.Japanese(kana.Reading, [kana.Reading]),
                // 後ろに未確定で残すときは、打ったままの英字 (github) で入力に戻す
                TypingClause.Typed typed => new Clause.English(typed.Raw ?? typed.Span.Text, [typed.Span.Text]) { Raw = typed.Raw },
                _ => null,
            };
            // 形を選んだ入力 (F6〜F10)・打ったまま見せる入力には出さない
            if (clause is null) return null;
            clauses.Add(clause);
        }
        // 打った記号の形は、表示と同じく並び全体で決める
        clauses = EngineClauses.WithSymbolWidths(input.Text, env, clauses);
        var selected = clauses.FindLastIndex(c => c is Clause.Japanese && c.Reading.Any(ch => ch != 'ー' && char.IsLetterOrDigit(ch)));
        if (selected < 0 || clauses[selected] is not Clause.Japanese { EngineCandidates: { } engine } last) return null;
        clauses[selected] = last with { Built = ClauseCandidates.Distinct([.. last.Built, .. ClauseCandidates.CandidateList(env, last.Reading, last.First, standalone: last.EngineAnswer)]) };
        var conversion = new Conversion(clauses, ConversionTrigger.Other, preferJapanese: false, selected);
        conversion = CandidateChoice.Expand(env, conversion, conversion.SelectedClause, engine);
        return conversion.SelectedClause.Candidates.Count > 1 ? conversion : null;
    }
}
