// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>変換ボックスに入力があるときのキー: 打つ・消す・Space・Enter・Tab・Esc・予測の候補。変換中のキー (ConvertingKeys) と表示の形を選ぶキー (FormKeys) は、先にそちらに渡す。</summary>
internal static class TypingKeys
{
    /// <summary>変換ボックスに入力があるときのキー。vk は、Ctrl のショートカットを読み替えたキー。</summary>
    internal static void Handle(CompositionState state, CompositionScene.WithInput scene, CompositionEnv env, KeyEvent e, int vk, int position)
    {
        var input = scene.Input;
        void Set(CompositionInput next)
        {
            scene = CompositionLifecycle.UpdateInput(state, input, next);
            input = next;
        }
        if (input.Reconversion is not null && vk == VirtualKeys.Escape)
        {
            CompositionLifecycle.Finish(state);
            return;
        }

        // 読みの途中を直している間も、カーソルを動かす・打つ・消す以外のキーは、カーソルを末尾に戻してから処理する
        if (CompositionText.HasTail(input.Text) && !(vk is VirtualKeys.Left or VirtualKeys.Right or VirtualKeys.Home or VirtualKeys.End or VirtualKeys.Back or VirtualKeys.Delete ||
                                          KeyStrokes.CharOf(e) is { } typed && !char.IsControl(typed) && !state.Modifier))
            Set(input with { Text = CompositionText.MergeTail(input.Text) });

        if (scene is CompositionScene.Converting converting && ConvertingKeys.Handle(state, converting, env, vk)) return;
        if (FormKeys.Handle(state, scene, env, vk)) return;

        switch (vk)
        {
            case VirtualKeys.Left or VirtualKeys.Right or VirtualKeys.Home or VirtualKeys.End when EditsReading(scene):
                // Esc でひらがなに戻した読みは、カーソルを動かして途中を直せる (打つ・消すのはカーソルの位置。日英の判定はし直さない)
                // カーソルを動かしたら、末尾に戻しても読みを直している途中 (打っても確定して新しく始めない)
                if (CompositionText.MoveCaret(input.Text, env, vk) is { } moved) Set(input with { Text = moved, ModeByKey = false });
                return;
            case VirtualKeys.Delete when CompositionText.HasTail(input.Text):
                Set(input with { Text = CompositionText.RemoveNext(input.Text) });
                return;
            case VirtualKeys.Back when CompositionText.HasTail(input.Text) && input.Text.Caret == 0:
                // カーソルが先頭なら消す文字は無い (後ろの読みは残す)
                return;
            case VirtualKeys.Convert or VirtualKeys.Down when env.Settings.EnglishFirstInput && input.Text.Mode == DisplayMode.HalfWidthAlphanumeric && !input.ModeByKey && !CompositionLifecycle.IsProtectedInput(scene):
                // 設定「英字を主に入力」: 変換キー / ↓ で、打った英字をローマ字として読んで変換する (issue #839)
                Set(input with { Text = CompositionText.Settle(input.Text with { Mode = DisplayMode.Hiragana }) });
                ConversionStart.StartConversion(state, input, env, preferJapanese: true);
                return;
            case VirtualKeys.Space when env.Settings.EnglishFirstInput && input.Text.Mode == DisplayMode.HalfWidthAlphanumeric && !input.ModeByKey && !CompositionLifecycle.IsProtectedInput(scene) &&
                                        !state.Shift:
                // 設定「英字を主に入力」: Space は変換ではなく、ふつうの空白として入力中の文字に足す (ls -la)
                Set(input with { Text = CompositionText.Append(input.Text, ' ') });
                return;
            case VirtualKeys.Convert:
                Set(input with { Text = CompositionText.Settle(input.Text) });
                ConversionStart.StartConversion(state, input, env, preferJapanese: true);
                return;
            case VirtualKeys.Return when CompositionPredictions.SelectedPrediction(input) is { } prediction:
                // 予測変換の候補を選んでいれば、それを確定する。
                CompositionCommit.CommitPrediction(state, input, env, prediction);
                return;
            case VirtualKeys.Return:
                if (CompositionLifecycle.IsProtectedInput(scene)) { CompositionCommit.CommitProtected(state, input, env, ""); return; }
                Set(input with { Text = CompositionText.Settle(input.Text) });
                CompositionCommit.Commit(state, scene, env);
                return;
            case VirtualKeys.Space when state.Shift:
                // Shift+Space: 英語と判定した語でも、ローマ字として読んで変換する (go → 語、camera → かめら)。
                Set(input with { Text = CompositionText.Settle(input.Text) });
                ConversionStart.StartConversion(state, input, env, ConversionTrigger.Space, preferJapanese: true);
                return;
            case VirtualKeys.Space when env.Settings.SeparateKeyRoles && !CompositionLifecycle.IsProtectedInput(scene):
                // 設定「入力中のキーの役割を分ける」: Space は英語・日本語の判定にかかわらず候補を開く (英字のまま確定して空白を入れない)。
                // 英字で見えている語も、英字を最初の候補に残し、ローマ字として読めれば日本語の候補も選べる (issue #199)
                Set(input with { Text = CompositionText.Settle(input.Text) });
                ConversionStart.StartConversion(state, input, env, ConversionTrigger.Space);
                return;
            case VirtualKeys.Space:
                // 保護区間 (メンション・URL・パス) の末尾は、自動変換せず原文のまま + 半角空白で確定する。
                if (CompositionLifecycle.IsProtectedInput(scene)) { CompositionCommit.CommitProtected(state, input, env, " "); return; }
                Set(input with { Text = CompositionText.Settle(input.Text) });
                // 英語と判定した語で終わっているなら、変換ではなく確定して空白を入れる
                // (日本語の部分は、ライブ変換が ON なら漢字にして、OFF なら見えているかなのまま確定)。
                // 数字だけ (1、12) は、前が英文なら確定して空白 (I have 2 cats)。それ以外は変換して ① 一 Ⅰ などの候補を出す。
                if (StartsConversionDespiteEnglish(input.Text, env))
                {
                    ConversionStart.StartConversion(state, input, env, ConversionTrigger.Space);
                }
                else if (SpaceCommitsMarkdownMarker(input))
                {
                    // Markdown の記号だけは、変換せず打った半角 + 空白で確定する
                    CompositionCommit.CommitText(state, env, ComposedText.English(CompositionText.Raw(CompositionText.Read(input.Text, env)) + " "), english: false, preserveText: true, rule: "Space: Markdown の記号なので打ったまま");
                }
                else if (SpaceCommitsAlphanumeric(input.Text, env) || CompositionCommit.EndsWithEnglish(input.Text, env))
                {
                    CompositionCommit.Commit(state, scene, env, suffix: " ");
                }
                else if (SpaceCommitsAutoEnglish(input.Text, env)) CompositionCommit.CommitText(state, env, ComposedText.English(CompositionText.Raw(CompositionText.Read(input.Text, env)) + " "), english: true, CompositionText.Raw(CompositionText.Read(input.Text, env)), rule: "Space: かなにならない子音で終わる英単語");
                else
                {
                    ConversionStart.StartConversion(state, input, env, ConversionTrigger.Space);
                }
                return;
            case VirtualKeys.Back:
                Set(input with { Text = CompositionText.RemoveLast(input.Text, env) });
                CompositionLifecycle.FinishIfEmpty(state, input);
                return;
            case 0x2E /* Delete */ when CompositionPredictions.SelectedPrediction(input) is { } prediction && env.Services.Predictor?.Phrases is { } phrases:
                // 予測の候補を選んでいる間の Delete: その語句を学習から消す (issue #349)
                phrases.Forget(prediction.Text);
                Set(input with { Predictions = null });
                return;
            case VirtualKeys.Escape when input.Predictions is { Index: >= 0 } selecting:
                // 予測の候補を選んでいたら、選ぶのをやめるだけ (打った内容は残す)。
                Set(input with { Predictions = selecting with { Index = -1 } });
                return;
            case VirtualKeys.Escape when env.Settings.EscStepsBack && FormKeys.StepBack(state, scene, env):
                return;
            case VirtualKeys.Escape:
                CompositionLifecycle.Finish(state);
                return;
            case VirtualKeys.Tab when CompositionSpelling.FindMisspelling(input, env) is { } typo:
                // もしかして: 書き間違いを直す。
                Set(CompositionSpelling.FixMisspelling(input, env, typo));
                return;
            case VirtualKeys.Tab when CompositionText.Suggestion(CompositionText.Read(input.Text, env), env) is not null:
                // 自動判定を使わないとき: 提案どおり英字にする。
                Set(input with { Text = input.Text with { SuggestionAccepted = true } });
                return;
            case VirtualKeys.Tab when CompositionPredictions.WithCurrentPredictions(input, env) is { Predictions: { Items.Count: > 0 } list } predicted:
                // 予測変換の候補を選ぶ (Tab で次、Shift+Tab で前。最後の次は選ばない状態に戻る)。
                var step = state.Shift ? -1 : 1;
                Set(predicted with { Predictions = list with { Index = (list.Index + 1 + step + list.Items.Count + 1) % (list.Items.Count + 1) - 1 } });
                return;
            case VirtualKeys.Tab when scene is CompositionScene.Typing && !state.Shift && env.Settings.TabConversion && TabStartsConversion(input.Text, env):
                // Space なら変換を始める場面の Tab は、Space と同じく変換を始める (Microsoft IME と同じ。空白を打とうとした意味ではない: issue #219)。
                Set(input with { Text = CompositionText.Settle(input.Text) });
                ConversionStart.StartConversion(state, input, env, ConversionTrigger.Tab);
                return;
            case VirtualKeys.Left or VirtualKeys.Right or VirtualKeys.Up or VirtualKeys.Down when !CompositionText.IsAlphanumeric(CompositionText.Read(input.Text, env), env):
                // 変換前でも矢印キーで文節の選択に入る (Mac のライブ変換と同じ)。
                ConvertingKeys.EnterClauseSelection(state, input, env, vk);
                return;
        }

        if (input.Text.KanaInput && KeyStrokes.KanaOf(state, e, position) is { } key)
        {
            input = CommitBeforeTyping(state, scene, env);
            Set(input with { Text = CompositionText.AppendKana(input.Text, key.Raw, key.Kana) });
            return;
        }

        if (KeyStrokes.CharOf(e) is { } ch && !char.IsControl(ch) && ch != ' ')
        {
            // 打ち始めの ・ を Space で / にしてから打った名前 (/help) は、/ を確定して半角のままアプリへ渡す。
            if (scene is CompositionScene.Converting { Conversion.ChosenClauses: [{ Text: "/" }] } && CompositionText.IsSlashAtStart(CompositionText.Read(input.Text, env)) && SigilWord.IsNameChar(ch))
            {
                CompositionCommit.Commit(state, scene, env);
                KeyStrokes.PassKey(state, env);
                return;
            }
            input = CommitBeforeTyping(state, scene, env);
            Set(input with { Text = CompositionText.Append(input.Text, ch) });
            return;
        }

        // 矢印 (英字だけのとき)・Tab・Delete などは確定してから通す。
        CompositionCommit.Commit(state, scene, env);
        KeyStrokes.PassKey(state, env);
    }

    /// <summary>
    /// 変換中に次の文字を打ったとき。普通は今の候補で確定して新しい入力を始める (Microsoft IME と同じ)。
    /// 設定「変換したあとに続けて打っても確定しない」が ON なら、変換をやめて打った文字を続けて入れる。選んでいた候補は覚えておき、
    /// もう一度変換したときに同じ読みの文節で使う (issue #123)。
    /// </summary>
    private static CompositionInput CommitOrKeepConversion(CompositionState state, CompositionScene.Converting scene, CompositionEnv env)
    {
        var input = scene.Input;
        if (!env.Settings.ContinueAfterConversion || input.Reconversion is not null)
        {
            CompositionCommit.Commit(state, scene, env);
            return CompositionLifecycle.Begin(state, env);
        }
        var kept = input.KeptChoices;
        foreach (var clause in scene.Conversion.ChosenClauses.Where(c => !c.IsEnglish)) kept = kept.SetItem(clause.Reading, clause.Text);
        var next = input with { ModeByKey = false, EscReverted = false, KeptChoices = kept };
        CompositionLifecycle.StopConverting(state, next);
        return next;
    }

    /// <summary>
    /// 入力中に次の文字を打ったとき。変換中なら、今の候補で確定して新しい入力を始める (IME と同じ。設定で、確定せずに続けることもできる)。
    /// F6〜F10 でかな・英字にしたあとなら、見えているとおりに確定して新しい入力を始める (続けて打った文字までカタカナ・大文字にしない)。
    /// 打った文字を入れる入力を返す。
    /// </summary>
    internal static CompositionInput CommitBeforeTyping(CompositionState state, CompositionScene.WithInput scene, CompositionEnv env)
    {
        var input = scene.Input;
        if (scene is CompositionScene.Converting converting) return CommitOrKeepConversion(state, converting, env);
        // F7・Esc などで表示を変えた後に打ったら、確定して新しく打ち始める (カーソルを動かしたら ModeByKey を外し、カーソルの位置に打つ)
        if (input.ModeByKey)
        {
            CompositionCommit.Commit(state, scene, env);
            return CompositionLifecycle.Begin(state, env);
        }
        if (CompositionPredictions.SelectedPrediction(input) is { } prediction)
        {
            // Tab で予測の候補を選んだあとに続けて打ったら、その候補で確定して新しい入力を始める (選ぶ前の打ちかけに戻さない)
            CompositionCommit.CommitPrediction(state, input, env, prediction);
            return CompositionLifecycle.Begin(state, env);
        }
        return input;
    }

    /// <summary>
    /// Space を押したときに、変換ではなく確定して空白を入れる場面か (英語で終わる 3 条件)。
    /// 例: hello (英語と判定) → true、kana → false。Tab で変換を始めるかの判定にも使う。
    /// </summary>
    private static bool SpaceCommitsAsEnglish(CompositionTextState text, CompositionEnv env) => SpaceCommitsAlphanumeric(text, env) || CompositionCommit.EndsWithEnglish(text, env) || SpaceCommitsAutoEnglish(text, env);

    private static bool SpaceCommitsMarkdownMarker(CompositionInput input) => input.Text.Mode == DisplayMode.Auto && CompositionText.IsMarkdownMarker(input.Text);

    private static bool SpaceCommitsAlphanumeric(CompositionTextState text, CompositionEnv env) =>
        CompositionText.IsAlphanumericAt(CompositionText.Read(text, env), env, final: true) && !(text.Mode == DisplayMode.Auto && CompositionText.IsNumeric(CompositionText.Read(text, env)) && CompositionText.Raw(CompositionText.Read(text, env)).All(char.IsAsciiDigit) && env.Context().PrecedingEnglish != true);

    private static bool SpaceCommitsAutoEnglish(CompositionTextState text, CompositionEnv env) => text.Mode == DisplayMode.Auto && env.Detector.Words.IsEnglishAtWordEnd(CompositionText.Raw(CompositionText.Read(text, env)), !env.Settings.AutoDetection);

    /// <summary>
    /// Space の分岐で変換を始める (StartConversion に行く) 場面か。Tab で始めるときも同じ場面に限る (issue #219)。
    /// </summary>
    private static bool TabStartsConversion(CompositionTextState text, CompositionEnv env)
    {
        // 保護区間が語の途中にあり、その後にかなが続く入力も Tab 変換しない。
        // IsProtectedInput は末尾が保護区間かだけを見るため、ここでは全区間を調べる。
        if (text.Mode == DisplayMode.Auto && CompositionText.ProtectedSpans(CompositionText.Read(text, env)).Count > 0) return false;
        return StartsConversionDespiteEnglish(text, env) || !SpaceCommitsAsEnglish(text, env);
    }

    /// <summary>
    /// 英語と判定しても Space・Tab で変換を始める入力: 打った英字全体を読みとして登録した語 (ユーザー辞書の zh → ←、略入力の ast → 明日) と、
    /// 関数記法のユーティリティ変換 (hex(dadada)・uuid()・unix() など)。
    /// </summary>
    private static bool StartsConversionDespiteEnglish(CompositionTextState text, CompositionEnv env) =>
        ConversionStart.HasRegisteredReading(text, env) ||
        (!text.KanaInput && text.Mode == DisplayMode.Auto && CompositionText.Raw(CompositionText.Read(text, env)) is var raw &&
            (Utility.UtilityConversions.Parse(raw) is not null || env.Settings.ClipboardCandidates && Utility.ClipboardConversion.IsFunctionTrigger(raw)));

    /// <summary>Esc でひらがなに戻した読みを直している (← → でカーソルを動かせる)。</summary>
    private static bool EditsReading(CompositionScene.WithInput scene) =>
        scene is CompositionScene.Typing { Input: { EscReverted: true, Reconversion: null, Text: { Mode: DisplayMode.Hiragana, KanaInput: false } } };
}
