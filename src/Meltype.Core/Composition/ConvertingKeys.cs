// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;

namespace Meltype.Composition;

/// <summary>変換中のキー: 文節の移動・候補を選ぶ・区切りを動かす・文節までの確定・選んだ文節だけの F6〜F10 と Esc。</summary>
internal static class ConvertingKeys
{
    /// <summary>変換中だけ意味を持つキー。処理したら true。</summary>
    internal static bool Handle(CompositionState state, CompositionScene.Converting scene, CompositionEnv env, int vk)
    {
        var (input, conversion) = (scene.Input, scene.Conversion);
        void Set(Conversion changed) => CompositionLifecycle.Update(state, scene, changed);
        var shift = state.Shift;
        if (env.Settings.AtokConversionKeys)
        {
            // ATOK と同じ: ← → で文節の区切りを変え、Shift + ← → で文節を移る。↓ で選んだ文節までを確定する
            if (vk is VirtualKeys.Left or VirtualKeys.Right) shift = !shift;
            if (vk == VirtualKeys.Down)
            {
                CompositionCommit.ThroughSelectedClause(state, scene, env);
                return true;
            }
        }
        switch (vk)
        {
            case VirtualKeys.Space when shift:
                // Shift+Space: 前の候補へ (Microsoft IME と同じ。Mac でも Shift を押したまま Space で戻れるように: issue #140)
                Set(ClauseCandidates.NextCandidate(scene.Input, conversion, env, -1));
                return true;
            case VirtualKeys.Convert:
            case VirtualKeys.Space:
            case VirtualKeys.Down:
                Set(ClauseCandidates.NextCandidate(scene.Input, conversion, env, +1));
                return true;
            case VirtualKeys.Up:
                Set(ClauseCandidates.NextCandidate(scene.Input, conversion, env, -1));
                return true;
            case VirtualKeys.PageDown:
                // 候補の一覧のページ送り (Microsoft IME と同じ。アプリに通すと確定してしまっていた: issue #1016)
                Set(ClauseCandidates.NextCandidatePage(scene.Input, conversion, env, +1));
                return true;
            case VirtualKeys.PageUp:
                Set(ClauseCandidates.NextCandidatePage(scene.Input, conversion, env, -1));
                return true;
            case VirtualKeys.Right when shift:
                Set(ClauseResize.Resize(input, conversion, env, +1));
                return true;
            case VirtualKeys.Left when shift:
                Set(ClauseResize.Resize(input, conversion, env, -1));
                return true;
            case VirtualKeys.Right:
                conversion = ConversionStart.SplitWholeSentence(conversion);
                Set(conversion.WithSelected(Math.Min(conversion.Selected + 1, conversion.Clauses.Count - 1)));
                return true;
            case VirtualKeys.Left:
                conversion = ConversionStart.SplitWholeSentence(conversion);
                Set(conversion.WithSelected(Math.Max(conversion.Selected - 1, 0)));
                return true;
            case VirtualKeys.Return when shift && env.Settings.PartialCommit:
                CompositionCommit.ThroughSelectedClause(state, scene, env);
                return true;
            case VirtualKeys.Return:
                CompositionCommit.Commit(state, scene, env);
                return true;
            case VirtualKeys.F6 or VirtualKeys.F7 or VirtualKeys.F8 or VirtualKeys.F9 or VirtualKeys.F10
                when env.Settings.FunctionKeysAffectSelectedClause && conversion.Clauses.Count > 1:
                // 書き換えた文節 (敬語) は、候補で元の文字に戻すか書き換えたまま確定するだけで、形を変えない
                if (conversion.SelectedClause.Clause is not Clause.Rewritten && ApplyFunctionKeyToClause(conversion, vk) is { } applied) Set(applied);
                return true;
            case VirtualKeys.Tab when CompositionSpelling.FindMisspelling(input, env) is { } typo:
                // もしかして: 書き間違いを直して変換し直す。
                ConversionStart.StartConversion(state, CompositionSpelling.FixMisspelling(input, env, typo), env);
                return true;
            case VirtualKeys.Tab when conversion.StartedBy == ConversionTrigger.Tab:
                // Tab で始めた変換の中では、Tab が次の候補、Shift+Tab が前の候補 (issue #219)。
                Set(ClauseCandidates.NextCandidate(scene.Input, conversion, env, shift ? -1 : +1));
                return true;
            case VirtualKeys.Escape when env.Settings.EscRevertsSelectedClause && conversion.Clauses.Count > 1 && conversion.SelectedClause.Clause is Clause.Rewritten:
                // 書き換えた文節 (敬語) は、かなに戻さない
                return true;
            case VirtualKeys.Escape when env.Settings.EscRevertsSelectedClause && conversion.Clauses.Count > 1 &&
                                         conversion.SelectedClause is { IsEnglish: false } clause && clause.Text != clause.Reading:
                // 設定「変換中の Esc は選んだ文節だけをかなに戻す」: 選んでいる文節だけをひらがなにして、変換は続ける (issue #670)
                Set(ChooseForm(conversion, clause.Reading));
                return true;
            case VirtualKeys.Back:
            case VirtualKeys.Escape:
                // 変換を取り消して、かなの入力に戻る。
                CompositionLifecycle.StopConverting(state, input);
                return true;
            case >= 0x31 and <= 0x39 when !shift && !input.Text.KanaInput && env.Settings.NumberKeysSelectCandidates:
            case >= 0x61 and <= 0x69 when !shift && env.Settings.NumberKeysSelectCandidates:
                // 候補の一覧の番号 (1〜9) で選ぶ。番号の無い候補 (一覧より後ろ) なら、普通に打った数字として扱う。
                // かな入力では数字の段のキーは ぬふあうえおやゆよ なので、テンキーだけで選ぶ。
                // 設定「変換中の数字キーで候補を選ぶ」が OFF なら、上の段もテンキーも普通に打った数字 (今の候補で確定して入力する: issue #989)。
                return SelectByNumber(state, scene, env, vk >= 0x61 ? vk - 0x61 : vk - 0x31);
            default:
                return false;
        }
    }

    /// <summary>
    /// 数字キーで、今見えている候補の一覧のページから選ぶ (2 → そのページの 2 番目)。選んだら次の文節へ進み、
    /// 最後の文節なら確定する (Microsoft IME と同じく、番号で選んだ候補はそのまま使う)。
    /// </summary>
    private static bool SelectByNumber(CompositionState state, CompositionScene.Converting scene, CompositionEnv env, int row)
    {
        var conversion = ClauseCandidates.ExpandSelected(scene.Conversion, env);
        var clause = conversion.SelectedClause;
        var candidates = clause.Candidates;
        var index = Math.Max(0, clause.Index) / ClauseCandidates.CandidatePageSize * ClauseCandidates.CandidatePageSize + row;
        if (index >= candidates.Count)
        {
            CompositionLifecycle.Update(state, scene, conversion);
            return false;
        }
        conversion = ClauseCandidates.Choose(scene.Input, conversion, env, candidates[index]);
        if (conversion.Selected + 1 < conversion.Clauses.Count) CompositionLifecycle.Update(state, scene, conversion.WithSelected(conversion.Selected + 1));
        else CompositionCommit.Commit(state, CompositionLifecycle.Update(state, scene, conversion), env);
        return true;
    }

    /// <summary>変換前に矢印キーを押したとき: 文節に区切って、← なら最後の文節、→ なら最初の文節、↑ ↓ なら変換を始めたときの文節を選ぶ。</summary>
    internal static void EnterClauseSelection(CompositionState state, CompositionInput input, CompositionEnv env, int vk)
    {
        if (ConversionStart.StartConversion(state, input, env) is not { } scene) return;
        var conversion = ConversionStart.SplitWholeSentence(scene.Conversion);
        var shift = state.Shift;
        conversion = conversion.WithSelected(vk switch
        {
            VirtualKeys.Left => conversion.Clauses.Count - 1,
            VirtualKeys.Right => 0,
            _ => ConversionStart.InitialClause(env, conversion.Clauses),
        });
        if (shift && vk is VirtualKeys.Left or VirtualKeys.Right) conversion = ClauseResize.Resize(input, conversion, env, vk == VirtualKeys.Left ? -1 : +1);
        else if (vk == VirtualKeys.Up) conversion = ClauseCandidates.NextCandidate(scene.Input, conversion, env, -1);
        CompositionLifecycle.Update(state, scene, conversion);
    }

    /// <summary>
    /// 選んでいる文節で、キーで決めた形 text (文節だけの F6〜F10・Esc のかな) を選ぶ。一覧に無い形は、一覧の最後に並べる (<see cref="ClauseEdit.Added"/>)。
    /// 候補から選んだのと同じく、確定したら学習する。
    /// </summary>
    private static Conversion ChooseForm(Conversion conversion, string text)
    {
        var clause = conversion.SelectedClause;
        var added = clause.Candidates.Contains(text) || clause.Edit.Added.Contains(text) ? clause.Edit.Added : clause.Edit.Added.Add(text);
        return conversion.WithEdit(clause.Clause, clause.Edit with { Choice = text, Changed = true, Added = added });
    }

    /// <summary>
    /// 設定「変換中の F6〜F10 は選んだ文節だけに効かせる」: 選んでいる文節だけを、ひらがな / カタカナ / 半角カタカナ / 全角英数 / 半角英数にする。
    /// 英語の文節は、打った英字 (Reading) を英数に、ローマ字として読んだかな (Kana) をかなにする。
    /// 打った英字や読みが分からない文節 (かな入力、1 音の途中で区切れた文節) では、文全体に効かせずに何もしない (null)。issue #678
    /// </summary>
    private static Conversion? ApplyFunctionKeyToClause(Conversion conversion, int vk)
    {
        var clause = conversion.SelectedClause.Clause;
        var reading = clause.IsEnglish ? clause.Kana : clause.Reading;
        var raw = clause.IsEnglish ? clause.Reading : clause.Raw;
        var text = vk switch
        {
            VirtualKeys.F6 => reading,
            VirtualKeys.F7 => reading is null ? null : CompositionText.ToKatakana(reading),
            VirtualKeys.F8 => reading is null ? null : CompositionText.ToHalfWidthKatakana(CompositionText.ToKatakana(reading)),
            VirtualKeys.F9 => raw is null ? null : CompositionText.ToFullWidth(raw),
            _ => raw,
        };
        return text is null ? null : ChooseForm(conversion, text);
    }
}
