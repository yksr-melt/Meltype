// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;
using Meltype.Libraries.Chars;

namespace Meltype.Composition;

/// <summary>入力全体の表示の形を選ぶキー (F6〜F10・無変換・ひらがなキー・半角/全角) と、Esc の一段戻し (TypingKeys の Esc から呼ぶ) の表示の形。</summary>
internal static class FormKeys
{
    /// <summary>入力全体の表示の形を選ぶキーなら、形を選んで true。変換中なら変換を抜ける。</summary>
    internal static bool Handle(CompositionState state, CompositionScene.WithInput scene, CompositionEnv env, int vk)
    {
        var input = scene.Input;
        switch (vk)
        {
            case VirtualKeys.NonConvert when CompositionLifecycle.NonConvertCyclesKana(scene, env.Settings):
                // ひらがな → 全角カタカナ → 半角カタカナ → ひらがな の順に循環する。自動判定中は、表示中の文字列にひらがな (長音を含む) があれば全角カタカナにし、なければひらがなにする。
                CompositionLifecycle.StopConverting(state, WithMode(scene, env, NextKanaCycleMode(scene, env)) with { ModeByKey = true });
                return true;
            case VirtualKeys.NonConvert when env.Settings.SeparateKeyRoles:
                // 無変換: 今までの入力を英字にする (F10 と同じ。続けて押すと大文字・小文字も切り替わる)
                CompositionLifecycle.StopConverting(state, AlphanumericMode(scene, env, DisplayMode.HalfWidthAlphanumeric) with { ModeByKey = true });
                return true;
            case VirtualKeys.Kana when env.Settings.SeparateKeyRoles:
                // ひらがな / カタカナ キー: 押すたびに ひらがな ⇔ カタカナ (漢字・英字の状態からは、まずひらがな)
                CompositionLifecycle.StopConverting(state, WithMode(scene, env, input.Text.Mode == DisplayMode.Hiragana && scene is CompositionScene.Typing ? DisplayMode.Katakana : DisplayMode.Hiragana) with { ModeByKey = true });
                return true;
            case VirtualKeys.F6: CompositionLifecycle.StopConverting(state, WithMode(scene, env, DisplayMode.Hiragana) with { ModeByKey = true }); return true;
            case VirtualKeys.F7: CompositionLifecycle.StopConverting(state, WithMode(scene, env, DisplayMode.Katakana) with { ModeByKey = true }); return true;
            case VirtualKeys.F8: CompositionLifecycle.StopConverting(state, WithMode(scene, env, DisplayMode.HalfWidthKatakana) with { ModeByKey = true }); return true;
            case VirtualKeys.F9: CompositionLifecycle.StopConverting(state, AlphanumericMode(scene, env, DisplayMode.FullWidthAlphanumeric) with { ModeByKey = true }); return true;
            case VirtualKeys.F10: CompositionLifecycle.StopConverting(state, AlphanumericMode(scene, env, DisplayMode.HalfWidthAlphanumeric) with { ModeByKey = true }); return true;
        }

        if (VirtualKeys.IsHankakuZenkaku(vk))
        {
            // 確定せずに日本語／英字へ切り替える
            CompositionLifecycle.StopConverting(state, WithMode(scene, env, CompositionText.IsAlphanumeric(CompositionText.Read(input.Text, env), env) ? DisplayMode.Hiragana : DisplayMode.HalfWidthAlphanumeric));
            return true;
        }
        return false;
    }

    /// <summary>
    /// 設定「Esc で一段ずつ戻す」: 見えている内容を 漢字 → ひらがな → 打ったローマ字 の順に一段戻す。見た目が変わらない段は飛ばす。
    /// 戻せる段が無ければ false (そのまま全部消す)。戻した語は日本語 / 英語の判定として覚えない (issue #676)。
    /// </summary>
    internal static bool StepBack(CompositionState state, CompositionScene.WithInput scene, CompositionEnv env)
    {
        var input = scene.Input;
        var before = LiveConversion.CurrentDisplay(input, env, final: false);
        // 今のモードより先の段だけ (ひらがなの次はローマ字。カタカナなどはひらがなへ)
        DisplayMode[] steps = input.Text.Mode switch
        {
            DisplayMode.Hiragana => [DisplayMode.HalfWidthAlphanumeric],
            DisplayMode.HalfWidthAlphanumeric => [],
            // 英字のまま見えている入力 (hello) は、かな (へっぉ) に変えても「一段戻す」にならない。戻せる段は無い (そのまま全部消す)
            DisplayMode.Auto when CompositionText.IsAlphanumeric(CompositionText.Read(input.Text, env), env) => [],
            _ => [DisplayMode.Hiragana, DisplayMode.HalfWidthAlphanumeric],
        };
        var left = LeaveConversion(scene, env);
        foreach (var mode in steps)
        {
            var next = left with { Text = left.Text with { Mode = mode, Case = LetterCase.AsTyped }, Learning = left.Learning with { EscReverted = true }, ModeByKey = true };
            if (LiveConversion.CurrentDisplay(next, env, final: false) == before) continue;
            CompositionLifecycle.StopConverting(state, next);
            return true;
        }
        return false;
    }

    /// <summary>無変換でのかなの循環の次の表示。ひらがな・全角カタカナ・半角カタカナで見えているときは輪の次へ進む。自動判定中は、表示中の文字列にひらがな (長音を含む) が含まれていれば全角カタカナにし、含まれていなければひらがなにする。</summary>
    private static DisplayMode NextKanaCycleMode(CompositionScene.WithInput scene, CompositionEnv env)
    {
        // 変換中は、まずひらがなに戻す
        if (scene is CompositionScene.Converting) return DisplayMode.Hiragana;
        var input = scene.Input;
        switch (input.Text.Mode)
        {
            case DisplayMode.Hiragana: return DisplayMode.Katakana;
            case DisplayMode.Katakana: return DisplayMode.HalfWidthKatakana;
            case DisplayMode.HalfWidthKatakana: return DisplayMode.Hiragana;
            case DisplayMode.Auto:
                // 自動判定中は、表示中の文字列にひらがな (長音を含む) が含まれているかで判定する。含まれていれば全角カタカナにし、含まれていなければひらがなにする。
                var shown = LiveConversion.CurrentDisplay(input, env, final: false);
                return shown.Length > 0 && shown.Any(KanaChars.IsHiraganaOrLongMark) ? DisplayMode.Katakana : DisplayMode.Hiragana;
            default: return DisplayMode.Hiragana;
        }
    }

    /// <summary>表示の形を mode にした入力 (変換中なら変換を抜けた入力)。</summary>
    private static CompositionInput WithMode(CompositionScene.WithInput scene, CompositionEnv env, DisplayMode mode)
    {
        var input = LeaveConversion(scene, env);
        return input with { Text = input.Text with { Mode = mode, Case = LetterCase.AsTyped } };
    }

    // 変換・自動の表示を抜けて表示の形を選ぶ入力。抜けた変換は確定の記録に、見えていた文節はかなにして確定したときの学習に残す
    private static CompositionInput LeaveConversion(CompositionScene.WithInput scene, CompositionEnv env) => scene switch
    {
        CompositionScene.Converting { Input: var input, Conversion: var conversion } =>
            input with { Learning = input.Learning with { LeftConversion = (conversion, input.Text.TypedRaw), KanaForm = CompositionCommit.FindKanaForm(scene, env) } },
        { Input: { Text.Mode: DisplayMode.Auto } input } => input with { Learning = input.Learning with { KanaForm = CompositionCommit.FindKanaForm(scene, env) } },
        _ => scene.Input,
    };

    /// <summary>
    /// F9 / F10: 英字にする。もう英字で見せているときに押すと、大文字・小文字を 打ったまま → すべて大文字 → 先頭だけ大文字 → … と切り替える
    /// (ai → AI → Ai → ai。Microsoft IME と同じ)。見た目の変わらない段 (打ったままが既にすべて大文字など) は飛ばす。
    /// </summary>
    private static CompositionInput AlphanumericMode(CompositionScene.WithInput scene, CompositionEnv env, DisplayMode mode)
    {
        var before = scene is CompositionScene.Converting ? null : LiveConversion.CurrentDisplay(scene.Input, env, final: false);
        var sameMode = scene is CompositionScene.Typing && scene.Input.Text.Mode == mode;
        var input = LeaveConversion(scene, env);
        if (!sameMode)
        {
            input = input with { Text = input.Text with { Mode = mode, Case = LetterCase.AsTyped } };
            // 設定「F9 / F10 の 1 回目は打ったまま」: 見えている内容にかかわらず、1 回目は打ったままにする (issue #515)
            if (env.Settings.AlphanumericKeyStartsAsTyped) return input;
            // 英単語と判定して英字で見せていた (Auto) ときは、F10 を押した時点で見た目が変わるように次の段へ進める。
            if (LiveConversion.CurrentDisplay(input, env, final: false) != before) return input;
        }
        for (var i = 0; i < 3; i++)
        {
            input = input with { Text = input.Text with { Case = (LetterCase)(((int)input.Text.Case + 1) % 3) } };
            if (LiveConversion.CurrentDisplay(input, env, final: false) != before) return input;
        }
        return input;
    }
}
