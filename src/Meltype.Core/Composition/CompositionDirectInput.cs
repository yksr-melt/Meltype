// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Input;

namespace Meltype.Composition;

/// <summary>英数状態の打鍵をすぐアプリに通し、ローマ字と分かったら未確定入力へ移す。</summary>
internal static class CompositionDirectInput
{
    /// <summary>英数状態の判定で、この時間打鍵が無ければ英語とみなして判定をやめる。</summary>
    private const long DirectHoldIdleMs = 700;

    /// <summary>無入力で保留を終える。通常の英数判定で次の打鍵を通すはずだった位置なら true。</summary>
    internal static bool Tick(CompositionState state, CompositionEnv env, long nowMs)
    {
        if (state.Scene is not CompositionScene.Judging judging || nowMs - judging.Word.LastKeyTime < DirectHoldIdleMs) return false;
        var passNext = judging.Word.ResumeAt > judging.Word.Keys.Count;
        judging = ResumeNormalHold(state, judging);
        if (judging.Word.Keys.Count > 0) Decide(state, judging, env, final: true);
        return passNext;
    }

    /// <summary>
    /// 英数の判定中のキー。英字は判定中の語に足す。母音の後の - は長音 (ro-maji → ろーまじ、de-ta → でーた)。英単語の途中にはまず出てこないので、ローマ字として
    /// 読めれば日本語に戻す。英語の接頭辞 (e-mail、co-op) かもしれないときは - も送って判定を続け、- の後ろで決める (e-mail → 英語、e-me-ru → えーめーる)。
    /// 英字以外のキー・Shift・Ctrl なら判定を打ち切り、英語として出して false (そのキーは普通に処理する。仮想キーコードは打った文字 (数字・記号) を表すので、入力した文字と同じく設定に従う)。
    /// </summary>
    internal static bool HandleKey(CompositionState state, CompositionScene.Judging judging, CompositionEnv env, KeyPress key)
    {
        var vk = key.Vk;
        if (VirtualKeys.IsLetter(vk) && !key.Shift && !key.Modifier)
        {
            Hold(state, judging, env, key);
            return true;
        }
        var part = LastHyphenPart(judging);
        if (vk == VirtualKeys.OemMinus && !key.Shift && !key.Modifier && part.Length > 0 &&
            env.Detector.Romaji.AnalyzeFragment(part) is { IsValid: true, Partial: "" })
        {
            var prefix = !judging.Word.Letters.Contains('-') && WordJudge.IsHyphenPrefix(part);
            judging = AddKey(state, judging, env, '-', 0, key.TimeMs, sent: prefix, KeyStrokes.PassedChar(key));
            if (prefix) return true;
            Diagnostics.Log.Decision($"英数状態でローマ字を検知: {Diagnostics.Log.Text(judging.Word.Letters, env.Settings.LogTypedText)} (母音の後の長音)");
            SwitchToJapanese(state, judging, env);
            return true;
        }
        Diagnostics.Log.Info($"英数状態の判定を打ち切り: {(env.Settings.LogTypedText ? $"キー 0x{vk:X2}" : "英字以外のキー")} (Shift {key.Shift})");
        ReleaseAsEnglish(state);
        return false;
    }

    internal static void Hold(CompositionState state, CompositionScene.Judging judging, CompositionEnv env, KeyPress key) =>
        Decide(state, AddKey(state, judging, env, VirtualKeys.ToLetter(key.Vk), key.Position, key.TimeMs, sent: true, KeyStrokes.PassedChar(key)), env, final: false);

    /// <summary>
    /// 判定中の語にキーを足す。sent なら、そのキーを判定を待たずにアプリへ送る。前は判定できるまで保留していたので、英単語 (can・game・today) は
    /// Space を押すまで画面に出ず、英数状態の入力が遅れて見えた。ローマ字と分かったら、送った分を BackSpace で消す。
    /// </summary>
    internal static CompositionScene.Judging AddKey(CompositionState state, CompositionScene.Judging judging, CompositionEnv env, char letter, int position, long timeMs, bool sent, char? passedChar)
    {
        if (sent) CompositionOutput.PassCurrent(env);
        var key = new JudgedKey(letter, position, sent ? passedChar ?? '\0' : null);
        return CompositionLifecycle.UpdateJudging(state, judging.Word with { Keys = judging.Word.Keys.Add(key), LastKeyTime = timeMs });
    }

    /// <summary>判定中の英字の、最後の - より後ろ (e-ma → ma)。- が無ければ全体。</summary>
    internal static string LastHyphenPart(CompositionScene.Judging judging)
    {
        var letters = judging.Word.Letters;
        return letters[(letters.LastIndexOf('-') + 1)..];
    }

    private static void Decide(CompositionState state, CompositionScene.Judging judging, CompositionEnv env, bool final)
    {
        var part = LastHyphenPart(judging);
        var verdict = judging.Word.ResumeAt is null ? Classify(env, part, judging.Word.Letters, final) : Verdict.Undecided;
        if (!final && (judging.Word.ResumeAt is not null || verdict == Verdict.English && CanWaitForRomaji(judging, env, part)))
        {
            if (judging.Word.ResumeAt is not { } resume)
            {
                // 英語と判定した直後の文字キーはアプリに通る。延長に失敗したら、その次からの打鍵を使う。
                CompositionLifecycle.UpdateJudging(state, judging.Word with { ResumeAt = judging.Word.Keys.Count + 1 });
                return;
            }
            if (DecideExtended(state, judging, env, part, resume) is not { } resumed) return;
            (judging, verdict) = resumed;
        }
        Diagnostics.Log.Info($"英数状態の判定: {Diagnostics.Log.Text(judging.Word.Letters, env.Settings.LogTypedText)}→ {verdict}{(final ? " (打ち終わり)" : "")}");
        if (verdict == Verdict.Japanese) SwitchToJapanese(state, judging, env);
        else if (verdict != Verdict.Undecided || final) ReleaseAsEnglish(state);
    }

    /// <summary>
    /// 英語と早く判定して延長している間の打鍵 (resume は通常の判定を再開する位置)。日本語・英語に決めたか、延長を続けるなら null。
    /// 通常の判定に戻すなら、戻した語と、再開する位置より後ろの判定。
    /// </summary>
    private static (CompositionScene.Judging Judging, Verdict Verdict)? DecideExtended(CompositionState state, CompositionScene.Judging judging, CompositionEnv env, string part, int resume)
    {
        var suffix = part[Math.Min(resume, part.Length)..];
        var verdict = Classify(env, suffix, suffix, final: false);
        var analysis = env.Detector.Romaji.Analyze(RomajiDetector.ReadCRow(part));
        var reading = analysis.Kana;
        var before = MatchingPrefix(judging, env);
        var englishPrefix = BuiltInWordChecker.Shared.HasPrefix(part);
        // memori には memorial の可能性がある。最後まで読めた語か、語に助詞が続いたところで切り替える。
        if (before is not null && part.Length >= ScoreEngine.MaxPendingKeys &&
            analysis is { IsValid: true, Partial.Length: 0, Tokens: [.., var last] } && !englishPrefix &&
            (CommonReadings.Words.Contains(reading) ||
             DictionaryDetector.StartsWithParticle(last.Romaji) == last.Romaji &&
             CommonReadings.Words.Contains(reading.AsSpan(0, reading.Length - last.Kana.Length))))
        {
            SwitchToJapanese(state, judging, env);
            return null;
        }
        // 6 打で英語と競合したときでも、次の子音と母音までで判断する (memori → memoriga)。
        if (before is not null && verdict != Verdict.Japanese && analysis.IsValid && part.Length < ScoreEngine.MaxPendingKeys + 2 &&
            CommonReadings.Words.HasPrefix(reading))
        {
            if (verdict is Verdict.English or Verdict.Unknown) CompositionLifecycle.UpdateJudging(state, judging.Word with { ResumeAt = part.Length + 1 });
            return null;
        }
        // restore のように語全体が英単語の先頭に一致する間は、末尾だけの判定で日本語にしない。
        if (englishPrefix || resume > part.Length || verdict is Verdict.English or Verdict.Unknown)
        {
            ReleaseAsEnglish(state);
            return null;
        }
        return (ResumeNormalHold(state, judging), verdict);
    }

    private static Verdict Classify(CompositionEnv env, string part, string held, bool final)
    {
        // 英語の接頭辞の後の - (e-、co-) の後ろだけで判定する。e-mail・co-op のような語全体の一致も見る。
        if (env.Detector.Words.IsHyphenatedEnglishWord(env.LearnedLanguages, held)) return Verdict.English;
        var verdict = part.Length == 0 ? Verdict.Undecided : env.ClassifyDirect!(part, final);
        // up や my も、ローマ字の打ちかけなら続きを待つ。
        if (verdict == Verdict.English && !final && held.Length <= 2 &&
            env.Detector.Romaji.AnalyzeFragment(part) is { IsValid: true, Partial.Length: > 0 })
            return Verdict.Undecided;
        return verdict;
    }

    private static bool CanWaitForRomaji(CompositionScene.Judging judging, CompositionEnv env, string part)
    {
        // 英単語の途中を拾い直した部分や、完成した英単語は通常の判定に任せる。
        if (env.Settings.InputStyle != InputStyle.Romaji || part.Length != judging.Word.Keys.Count ||
            part.Length >= ScoreEngine.MaxPendingKeys || BuiltInWordChecker.Shared.IsWord(part) ||
            MatchingPrefix(judging, env) is not { } before) return false;
        if (before.Length > 0 && (char.IsAsciiLetterOrDigit(before[^1]) || before[^1] is '@' or '_')) return false;
        return env.Detector.Romaji.Analyze(RomajiDetector.ReadCRow(part)) is { IsValid: true, Tokens.Count: > 0, Partial.Length: > 0 } analysis &&
            CommonReadings.Words.HasPrefix(analysis.Kana);
    }

    private static string? MatchingPrefix(CompositionScene.Judging judging, CompositionEnv env)
    {
        // 最後のキーはまだ送っていない。すでに送った分を、今回実際に読めた前文と照合する。
        var echoed = judging.Word.Sent[..^1];
        return env.EditableBefore is { } before && before.EndsWith(echoed, StringComparison.Ordinal) ? before[..^echoed.Length] : null;
    }

    /// <summary>英語と早く判定して延長していたら、通常の判定に戻す。</summary>
    internal static void ResumeNormalHold(CompositionState state)
    {
        if (state.Scene is CompositionScene.Judging judging) ResumeNormalHold(state, judging);
    }

    /// <summary>
    /// 延長していたら、再開する位置より前のキーを除いて通常の判定に戻した判定中の語。キーが残らなければ判定をやめる
    /// (やめたときも、キーの無い語を返す)。
    /// </summary>
    private static CompositionScene.Judging ResumeNormalHold(CompositionState state, CompositionScene.Judging judging)
    {
        if (judging.Word.ResumeAt is not { } resume) return judging;
        // 英字はすでにアプリに届いている。再送せず通常判定に残る末尾だけを持つ。
        var word = judging.Word with { Keys = judging.Word.Keys.RemoveRange(0, Math.Min(resume, judging.Word.Keys.Count)), ResumeAt = null };
        if (word.Keys.Count > 0) return CompositionLifecycle.UpdateJudging(state, word);
        CompositionLifecycle.ForgetDirectInput(state);
        return new CompositionScene.Judging(word);
    }

    /// <summary>ローマ字だった: 日本語入力に戻し、判定中の英字を変換ボックスに入れる。</summary>
    internal static void SwitchToJapanese(CompositionState state, CompositionScene.Judging judging, CompositionEnv env)
    {
        // 判定を待たずに送っていた英字を消して、変換ボックスに入れ直す。
        CompositionOutput.DeleteHeld(env, judging.Word.Sent);
        var input = CompositionLifecycle.BeginFromJudging(state, judging, env);
        var text = input.Text;
        // かな入力なら、判定と同じく設定のかな配列で打ち直す (#3081)。前置シフトの打ちかけは、次のキーに続けるので state に残す
        var layout = new KanaLayoutEngine(env.Settings.KanaLayout);
        foreach (var (c, position, _) in judging.Word.Keys)
        {
            if (!text.Options.KanaInput)
            {
                text = text.Append(c);
                continue;
            }
            (layout, var stroke) = layout.Down(position, shift: false, time: 0);
            text = stroke.Handled ? text.AppendKanaStroke(stroke, env) : text.Append(c);
            (layout, _) = layout.Up(position);
        }
        if (text.Options.KanaInput) state.Keys = state.Keys with { KanaLayout = layout };
        CompositionLifecycle.UpdateInput(state, input, input with { Text = text });
    }

    /// <summary>英語だった: 打鍵はもう送ってあるので、判定をやめるだけ。</summary>
    internal static void ReleaseAsEnglish(CompositionState state)
    {
        CompositionLifecycle.ForgetCorrectable(state);
        CompositionLifecycle.StartEnglishWord(state);
    }
}
