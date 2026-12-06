// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Detection;
using Meltype.Input;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>キーを場面ごとの処理に振り分ける。英数状態の自動判定、変換ボックスを開く最初の打鍵、かな配列。</summary>
internal static class CompositionKeys
{
    /// <summary>キーを 1 つ処理する。アプリに通さないなら true。</summary>
    internal static bool Handle(CompositionState state, CompositionEnv env, KeyPress key)
    {
        (state.Shift, state.Control, state.Modifier) = (key.Shift, key.Control, key.Modifier);
        if (!CompositionLifecycle.IsComposing(state) && !state.KanaLayout.ThumbHeld && (key.Modifier || !StartsComposition(state, env, key))) return false;
        state.Pressed.Add(key.Vk);
        HandleKey(state, env, new KeyEvent(key.Vk, key.Ch ?? 0, false, false, false, key.TimeMs), key.Position, key.PassedChar ?? key.Ch);
        return true;
    }

    /// <summary>変換ボックスを開くキーか。変換キーは選んだ文字の再変換、親指シフトのかな配列の 無変換・変換 は親指キー。</summary>
    private static bool StartsComposition(CompositionState state, CompositionEnv env, KeyPress key)
    {
        var direct = CompositionLifecycle.IsDirect(state);
        if (key.Vk == VirtualKeys.Convert && env.Selection is { Length: > 0 }) return true;
        if (key.Vk is VirtualKeys.Convert or VirtualKeys.NonConvert && !direct && CompositionLifecycle.KanaInput(env) &&
            env.Settings.KanaLayout is KanaLayout.Nicola or KanaLayout.NakayubiNicola or KanaLayout.Tron) return true;
        // かな入力: かなのキーならすべて入力を始める (StartWith)
        if (CompositionLifecycle.KanaInput(env) && !direct && Detection.KanaDetector.IsKanaKey(key.Position)) return true;
        // 日本語入力の Shift+Space・設定「スペースの幅」が全角の Space は、全角スペースにする (StartWith)
        if (key.Vk == VirtualKeys.Space) return key.Shift || !direct && env.Settings.SpaceWidth == Config.SpaceWidth.FullWidth;
        if (key.Ch is not { } c) return false;
        if (VirtualKeys.IsLetter(key.Vk) && char.IsAsciiLetter(c)) return true;
        // 句読点・かぎかっこ・長音・数字・記号 (Shift で打つものも)
        return StartsWithSymbol(c);
    }

    internal static void HandleRelease(CompositionState state, CompositionEnv env, int vk, int position)
    {
        var pressed = state.Pressed.Remove(vk);
        if (!CompositionLifecycle.IsComposing(state) && !state.KanaLayout.ThumbHeld) return;
        (state.KanaLayout, var kanaUp) = state.KanaLayout.Up(position);
        // 中指NICOLA: シフトのキーを押したまま先に離した文字キーを、シフト面で打ち直す
        if (kanaUp.Stroke.Handled && state.Scene is CompositionScene.WithInput) ApplyKanaStroke(state, env, kanaUp.Stroke);
        // 親指シフト: 文字に使わずに離した親指キーは、もとの働き (変換・無変換) をする
        if (kanaUp.ThumbTap && pressed)
        {
            HandleKey(state, env with { BypassKanaLayout = true }, new KeyEvent(vk, 0, false, false, false, 0), position, null);
        }
    }

    /// <param name="position">押したキーの位置 (<see cref="KeyPress.Position"/>)。かな配列・SKY 配列だけが使う。</param>
    private static void HandleKey(CompositionState state, CompositionEnv env, KeyEvent e, int position, char? passedChar)
    {
        var vk = e.Vk;
        if (!VirtualKeys.IsLetter(vk) || state.Shift || state.Modifier) CompositionDirectInput.ResumeNormalHold(state);
        if (state.Scene is CompositionScene.Judging judging)
        {
            if (VirtualKeys.IsLetter(vk) && !state.Shift && !state.Modifier)
            {
                CompositionDirectInput.Hold(state, judging, env, e, position, passedChar);
                return;
            }
            // 母音の後の - は長音 (ro-maji → ろーまじ、de-ta → でーた)。英単語の途中にはまず出てこないので、ローマ字として
            // 読めれば日本語に戻す。英語の接頭辞 (e-mail、co-op) かもしれないときは - も送って判定を続け、- の後ろで決める
            // (e-mail → 英語、e-me-ru → えーめーる)。
            var part = CompositionDirectInput.LastHyphenPart(judging);
            if (vk == VirtualKeys.OemMinus && !state.Shift && !state.Modifier && part.Length > 0 &&
                env.Detector.Romaji.AnalyzeFragment(part) is { IsValid: true, Partial: "" })
            {
                var prefix = !judging.Word.Letters.Contains('-') && WordJudge.IsHyphenPrefix(part);
                judging = CompositionDirectInput.AddKey(state, judging, env, '-', 0, e.TimeMs, sent: prefix, passedChar);
                if (prefix) return;
                Diagnostics.Log.Decision($"英数状態でローマ字を検知: {Diagnostics.Log.Text(judging.Word.Letters, env.Settings.LogTypedText)} (母音の後の長音)");
                CompositionDirectInput.SwitchToJapanese(state, judging, env);
                return;
            }
            // 英字以外のキー・Shift・Ctrl で判定を打ち切り、英語として出してから、そのキーを普通に処理する。
            // 仮想キーコードは打った文字 (数字・記号) を表すので、入力した文字と同じく設定に従う。
            Diagnostics.Log.Info($"英数状態の判定を打ち切り: {(env.Settings.LogTypedText ? $"キー 0x{vk:X2}" : "英字以外のキー")} (Shift {state.Shift})");
            CompositionDirectInput.ReleaseAsEnglish(state);
        }

        // 修飾キーの押下そのものは、変換ボックスを変えずにアプリに通す。Shift・Ctrl は続くキーのフラグとして届き、そこで大文字・文節の長さ・Ctrl のショートカットに使う。
        // 押下を使うと、Meltype キーボードのフックは押下を OS に届けないので、続くキーに Shift・Ctrl が付かない (#2012)。
        // 修飾キーだけではキャレットは動かないので、直前の語は確定し直せるままにする。Windows キーは単独で離すとスタートメニューに移るので、確定してから通す
        if (VirtualKeys.IsModifier(vk))
        {
            if (vk is VirtualKeys.LWin or VirtualKeys.RWin) CompositionCommit.CommitIfAny(state, env);
            CompositionOutput.PassCurrent(env);
            return;
        }
        // 何も打っていないときのテンキーの数字・記号は、変換ボックスに入れず、そのまま通す (半角で入る。Excel・CAD などで数値を打つとき: issue #460)。
        // 入力中なら今までどおり変換ボックスに入れる (3 + ji → 3時 のように続けて変換できる)
        if (state.Scene is not CompositionScene.WithInput && !state.Control && !state.Modifier && vk is >= 0x60 and <= 0x6F)
        {
            KeyStrokes.PassKey(state, env);
            return;
        }
        if (state.Control && state.Scene is CompositionScene.WithInput withInput)
        {
            if (ControlShortcuts.Translate(state, withInput, env, vk) is not { } translated) return;
            vk = translated;
        }
        else if (state.Modifier)
        {
            // Ctrl / Alt / Command のショートカットの前に確定する。
            CompositionCommit.CommitIfAny(state, env);
            KeyStrokes.PassKey(state, env);
            return;
        }
        if (!env.BypassKanaLayout && HandleKanaLayout(state, env, e, position)) return;

        if (state.Scene is CompositionScene.WithInput scene) TypingKeys.Handle(state, scene, env, e, vk, position);
        else StartWith(state, env, e, position, passedChar);
    }

    /// <summary>変換ボックスを開く記号・数字。</summary>
    internal static bool StartsWithSymbol(char c) => c is >= '!' and <= '~' && !char.IsAsciiLetter(c);

    /// <summary>変換ボックスが空のときの最初の打鍵。英字・句読点なら入力を始め、それ以外はそのまま通す。</summary>
    private static void StartWith(CompositionState state, CompositionEnv env, KeyEvent e, int position, char? passedChar)
    {
        var direct = CompositionLifecycle.IsDirect(state);
        if (e.Vk == VirtualKeys.Convert)
        {
            if (ConversionStart.ReconversionSelectionNow(env) is not { } selection || string.IsNullOrWhiteSpace(selection.Reading)) return;
            CompositionLifecycle.ForgetCorrectable(state);
            // ローマ字のまま入った文は、日本語にする所が無ければ何もしない (英字をローマ字として読んだ候補を出さない)
            if (ConversionStart.IsRomajiText(selection.Text))
            {
                ConversionStart.StartRomajiReconversion(state, env, selection);
                return;
            }
            var begun = CompositionLifecycle.Begin(state, env, reconversion: selection);
            var input = CompositionLifecycle.UpdateInput(state, begun, begun with { Text = CompositionText.AppendReading(begun.Text, selection.Reading) with { Mode = DisplayMode.Hiragana } }).Input;
            ConversionStart.StartConversion(state, input, env, preferJapanese: true);
            return;
        }
        // 日本語入力のときの Shift+Space は全角スペース (Microsoft IME と同じ: issue #24)。英数状態では普通の空白のまま。
        // 設定「スペースの幅」が全角では、Space が全角で Shift+Space が半角 (issue #259)
        var spaceWidth = env.Settings.SpaceWidth;
        if (e.Vk == VirtualKeys.Space && !direct && (spaceWidth == Config.SpaceWidth.FullWidth || state.Shift))
        {
            // 「スペースの幅」が半角なら Shift+Space も半角 (issue #708)
            var shifted = state.Shift;
            var halfWidth = spaceWidth switch
            {
                Config.SpaceWidth.FullWidth => shifted,
                Config.SpaceWidth.HalfWidth => true,
                Config.SpaceWidth.Standard => false,
                _ => throw new InvalidOperationException($"不明な SpaceWidth: {spaceWidth}"),
            };
            CompositionCommit.CommitText(state, env, ComposedText.Of(halfWidth ? SpanKind.English : SpanKind.Japanese, halfWidth ? " " : "　"), english: false);
            return;
        }
        // かな入力: かなのキーならすべて入力を始める (英数状態でなければ)。
        if (CompositionLifecycle.KanaInput(env) && !direct && KeyStrokes.KanaOf(state, e, position) is { } key)
        {
            var begun = CompositionLifecycle.Begin(state, env);
            CompositionLifecycle.UpdateInput(state, begun, begun with { Text = CompositionText.AppendKana(begun.Text, key.Raw, key.Kana) });
            return;
        }
        var c = KeyStrokes.CharOf(e);
        var letter = VirtualKeys.IsLetter(e.Vk) && c is { } l && char.IsAsciiLetter(l);
        if (letter && direct)
        {
            // 英数状態: ローマ字かどうか判定する (打鍵はすぐ送る)。大文字で始まる語は英語なのでそのまま通す。
            if (env.ClassifyDirect is null || state.Shift || char.IsAsciiLetterUpper(c!.Value))
            {
                Diagnostics.Log.Info($"英数状態: {Diagnostics.Log.Text(c.ToString()!, env.Settings.LogTypedText)}は大文字 / Shift なので英語のまま");
                KeyStrokes.PassKey(state, env);
                CompositionLifecycle.StartEnglishWord(state);
            }
            else CompositionDirectInput.Hold(state, CompositionLifecycle.StartJudging(state, env), env, e, position, passedChar);
            return;
        }
        // 句読点・かぎかっこ・長音・中黒・数字でも入力を始める (、。「」ー・)。英数状態ではそのまま通す。
        if (letter || (c is { } symbol && StartsWithSymbol(symbol) && !direct))
        {
            var begun = CompositionLifecycle.Begin(state, env);
            CompositionLifecycle.UpdateInput(state, begun, begun with { Text = CompositionText.Append(begun.Text, c!.Value) });
            return;
        }
        KeyStrokes.PassKey(state, env);
    }

    /// <summary>
    /// JIS かな以外のかな配列 (月・花・NICOLA・中指NICOLA・TRON) と SKY 配列の打鍵 (issue #1415)。配列のキーとして扱ったら true。
    /// 単打は打ったキーの表記も持つ。前置シフト・同時打鍵のキーは表示にだけ使う。
    /// </summary>
    private static bool HandleKanaLayout(CompositionState state, CompositionEnv env, KeyEvent e, int position)
    {
        var direct = CompositionLifecycle.IsDirect(state);
        if (!CompositionLifecycle.KanaInput(env) && !direct && env.Settings.RomajiLayout == RomajiLayout.Sky)
        {
            // SKY 配列: キーをローマ字の綴りにして足す。英語の判定はしない (ひらがなで見せる)
            if (state.Shift || SkyLayout.Romaji(position) is not { } romaji) return false;
            var input = state.Scene is CompositionScene.WithInput scene ? TypingKeys.CommitBeforeTyping(state, scene, env) : CompositionLifecycle.Begin(state, env);
            var text = input.Text.Mode == DisplayMode.Auto ? input.Text with { Mode = DisplayMode.Hiragana } : input.Text;
            CompositionLifecycle.UpdateInput(state, input, input with { Text = romaji.Aggregate(text, CompositionText.Append) });
            return true;
        }
        var layout = CompositionLifecycle.KanaInput(env) && !direct ? env.Settings.KanaLayout : KanaLayout.Jis;
        if (state.KanaLayout.Layout != layout) state.KanaLayout = new KanaLayoutEngine(layout);
        if (layout == KanaLayout.Jis) return false;
        // 親指キーは (入力していないとき・変換中も) 受け取っておき、文字に使わずに離したらもとの働き (再変換・変換・無変換) をする
        // (文頭の 変換 + W を再変換にしない・変換中の 変換 + W をシフト面にする。親指シフトの配列では親指キーで変換ボックスを開く: StartsComposition)
        // 前置シフトの直後の BackSpace は、シフトのキーを打ち消す (前の文字は消さない)
        if (e.Vk == VirtualKeys.Back && state.KanaLayout.HasPrefix)
        {
            state.KanaLayout = state.KanaLayout.WithoutPending();
            return true;
        }
        var shift = state.Shift;
        (state.KanaLayout, var stroke) = state.KanaLayout.Down(position, shift, e.TimeMs);
        if (!stroke.Handled)
        {
            // 配列のキー以外 (BackSpace・Enter・Esc・Space など): 打ちかけの前置シフトを忘れる
            state.KanaLayout = state.KanaLayout.WithoutPending();
            // 配列の表で空いているかなのキー (月配列の 1 や ]) は何も入れない (JIS かなの文字を入れない)
            return !shift && Detection.KanaDetector.IsKanaKey(position);
        }
        ApplyKanaStroke(state, env, stroke);
        return true;
    }

    private static void ApplyKanaStroke(CompositionState state, CompositionEnv env, KanaStroke stroke)
    {
        if (stroke.Kana.Length == 0 && stroke.RemoveLast == 0) return;
        var input = state.Scene is not CompositionScene.WithInput scene ? CompositionLifecycle.Begin(state, env)
            : stroke.RemoveLast == 0 ? TypingKeys.CommitBeforeTyping(state, scene, env) : scene.Input;
        var text = input.Text;
        for (var i = 0; i < stroke.RemoveLast && !text.IsEmpty; i++) text = CompositionText.RemoveLast(text, env);
        var next = CompositionLifecycle.UpdateInput(state, input, input with { Text = CompositionText.AppendLayoutKana(text, stroke.Kana, stroke.Keys, stroke.Repeat) }).Input;
        CompositionLifecycle.FinishIfEmpty(state, next);
    }
}
