// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Composition;

/// <summary>
/// 入力状態の寿命。場面 (<see cref="CompositionScene"/>) を移すのはここだけ。
/// 場面と寿命の違う値 (直前の確定・押したキー) は、フォーカス・キャレットの移動などに分けて消す。
/// </summary>
internal static class CompositionLifecycle
{
    /// <summary>出来事の最後。入力が終わったら、押したキーを忘れる。</summary>
    internal static void EndEvent(CompositionState state)
    {
        // 親指キーを押したままなら、離したことを受け取るまで受け取り続ける (文頭で親指キーだけを押したとき。変換ボックスは空)
        if (IsComposing(state) || state.Keys.KanaLayout.ThumbHeld) return;
        state.Keys = state.Keys with { Pressed = [] };
    }

    /// <summary>入力を覚えないように求める入力欄に入った: 今の入力を、欄を離れて確定しても学習しない入力にする。</summary>
    internal static void MarkPrivate(CompositionState state)
    {
        CompositionScene WithPrivateInput(CompositionScene.WithInput scene) => scene.With(scene.Input with { Learning = scene.Input.Learning with { Private = true } });
        state.Scene = state.Scene.Match(new CompositionScene.Cases<CompositionScene>
        {
            Japanese = Keep,
            Direct = Keep,
            Judging = judging => new CompositionScene.Judging(judging.Word with { Private = true }),
            EnglishWord = Keep,
            Typing = WithPrivateInput,
            Converting = WithPrivateInput,
        });
    }

    /// <summary>場面を移さない。</summary>
    private static CompositionScene Keep(CompositionScene scene) => scene;

    // #2737: 欄の属性が確定前に変わっても、学習しない欄で打った入力を学習や誤判定の報告に残さない。
    internal static bool IsPrivate(CompositionInput input, CompositionEnv env) => input.Learning.Private || env.PrivateField;

    internal static bool Learning(CompositionState state, CompositionInput input, CompositionEnv env) => env.Settings.LearningEnabled && !IsPrivate(input, env);

    internal static bool KanaInput(CompositionEnv env) => env.Settings.InputStyle == Config.InputStyle.Kana;

    /// <summary>英語とも日本語とも読める語を、次の語の文脈に合わせて確定し直すか。</summary>
    internal static bool AutoCorrect(CompositionEnv env) => env.Settings.AutoCorrectAfterCommit && env.Settings.AutoDetection;

    /// <summary>変換ボックスに入力中か、英数状態で打ち始めの語を判定中か。</summary>
    internal static bool IsComposing(CompositionState state) => state.Scene.Match(new CompositionScene.Cases<bool>
    {
        Japanese = _ => false,
        Direct = _ => false,
        Judging = _ => true,
        EnglishWord = _ => false,
        Typing = _ => true,
        Converting = _ => true,
    });

    /// <summary>変換して候補を選んでいるか。</summary>
    internal static bool IsConverting(CompositionState state) => state.Scene is CompositionScene.Converting;

    /// <summary>英数 (直接入力) か。</summary>
    internal static bool IsDirect(CompositionState state) => state.Scene.Match(new CompositionScene.Cases<bool>
    {
        Japanese = _ => false,
        Direct = _ => true,
        Judging = _ => true,
        EnglishWord = _ => true,
        Typing = typing => typing.Input.Direct,
        Converting = converting => converting.Input.Direct,
    });

    /// <summary>英数状態で英語と判定した語の続きを打っているか。</summary>
    internal static bool InEnglishWord(CompositionState state) => state.Scene.Match(new CompositionScene.Cases<bool>
    {
        Japanese = _ => false,
        Direct = _ => false,
        Judging = judging => judging.Word.InEnglishWord,
        EnglishWord = _ => true,
        Typing = _ => false,
        Converting = _ => false,
    });

    /// <summary>英数 (直接入力) にする・やめる。入力中なら、入力が終わったときの英数 / 日本語を変える。</summary>
    internal static void SetDirect(CompositionState state, bool direct)
    {
        CompositionScene Return(CompositionScene.WithInput scene) => scene.With(scene.Input with { Direct = direct });
        state.Scene = state.Scene.Match(new CompositionScene.Cases<CompositionScene>
        {
            Japanese = scene => direct ? Idle(true) : Keep(scene),
            Direct = scene => direct ? Keep(scene) : Idle(false),
            Judging = scene => direct ? Keep(scene) : Idle(false),
            EnglishWord = scene => direct ? Keep(scene) : Idle(false),
            Typing = Return,
            Converting = Return,
        });
    }

    /// <summary>何も打っていない場面。</summary>
    private static CompositionScene Idle(bool direct) => direct ? new CompositionScene.Direct() : new CompositionScene.Japanese();

    /// <summary>英数状態で打ち始めた語の判定を始める。</summary>
    internal static CompositionScene.Judging StartJudging(CompositionState state, CompositionEnv env)
    {
        var judging = new CompositionScene.Judging(new JudgedWord([], 0, null, env.PrivateField, InEnglishWord(state)));
        state.Scene = judging;
        return judging;
    }

    /// <summary>判定中の語を word にした場面にする。</summary>
    internal static CompositionScene.Judging UpdateJudging(CompositionState state, JudgedWord word)
    {
        if (state.Scene is not CompositionScene.Judging) throw new InvalidOperationException("英数の判定中ではない");
        var judging = new CompositionScene.Judging(word);
        state.Scene = judging;
        return judging;
    }

    /// <summary>英数状態で打ち始めた語が英語だった。</summary>
    internal static void StartEnglishWord(CompositionState state) => state.Scene = new CompositionScene.EnglishWord();

    /// <summary>英数状態で打っている語を忘れる (キャレットが動いた・入力モードが変わった)。</summary>
    internal static void ForgetDirectInput(CompositionState state) => state.Scene = state.Scene.Match(new CompositionScene.Cases<CompositionScene>
    {
        Japanese = Keep,
        Direct = Keep,
        Judging = _ => Idle(true),
        EnglishWord = _ => Idle(true),
        Typing = Keep,
        Converting = Keep,
    });

    /// <summary>英語と判定した語の続きではなくなった (英数字でない文字を打った)。</summary>
    internal static void LeaveEnglishWord(CompositionState state) => state.Scene = state.Scene.Match(new CompositionScene.Cases<CompositionScene>
    {
        Japanese = Keep,
        Direct = Keep,
        Judging = judging => new CompositionScene.Judging(judging.Word with { InEnglishWord = false }),
        EnglishWord = _ => Idle(true),
        Typing = Keep,
        Converting = Keep,
    });

    /// <summary>変換ボックスの入力を始める。</summary>
    internal static CompositionInput Begin(CompositionState state, CompositionEnv env, bool privateInput = false, ReconversionSelection? reconversion = null)
    {
        var kana = KanaInput(env);
        var input = new CompositionInput
        {
            Text = new CompositionTextState
            {
                // 設定「英字を主に入力」: 判定せず、打った英字のまま見せる (issue #839)
                Mode = env.Settings.EnglishFirstInput && !kana ? DisplayMode.HalfWidthAlphanumeric : DisplayMode.Auto,
                KanaInput = kana,
                EnglishMentions = env.Settings.EnglishMentions,
                SlashAtStart = env.SlashAtStart,
                FullWidthParentheses = env.Settings.FullWidthParentheses,
                SquareBrackets = env.Settings.SquareBrackets,
            },
            Direct = IsDirect(state),
            Learning = LearningRecord.Of(env.PrivateField || privateInput),
            Reconversion = reconversion,
        };
        // ライブ変換の控えは 1 回の入力の間だけ使う (前の入力の後に登録した語・変わった設定・変換エンジンの失敗を持ち越さない)
        state.LiveCache.Clear();
        state.Scene = new CompositionScene.Typing(input);
        return input;
    }

    /// <summary>英数状態で打った語がローマ字だった: 日本語に戻し、変換ボックスの入力を始める。</summary>
    internal static CompositionInput BeginFromJudging(CompositionState state, CompositionScene.Judging judging, CompositionEnv env)
    {
        state.Scene = Idle(false);
        return Begin(state, env, judging.Word.Private);
    }

    /// <summary>変換して候補を選ぶ場面にする。conversion が null (変換する文節が無い) なら、打っている場面。</summary>
    internal static CompositionScene.Converting? Convert(CompositionState state, CompositionInput input, Conversion? conversion)
    {
        if (conversion is null)
        {
            StopConverting(state, input);
            return null;
        }
        var converting = new CompositionScene.Converting(input, conversion);
        state.Scene = converting;
        return converting;
    }

    /// <summary>変換中の場面の変換を conversion にした場面にする。</summary>
    internal static CompositionScene.Converting Update(CompositionState state, CompositionScene.Converting scene, Conversion conversion)
    {
        var converting = new CompositionScene.Converting(scene.Input, conversion);
        state.Scene = converting;
        return converting;
    }

    /// <summary>今の場面 (打っている・変換中) の入力 previous を next にする。変換中なら変換はそのまま。今の場面の入力が previous でなければ例外にする。</summary>
    internal static CompositionScene.WithInput UpdateInput(CompositionState state, CompositionInput previous, CompositionInput next)
    {
        if (state.Scene is not CompositionScene.WithInput scene || !ReferenceEquals(scene.Input, previous))
            throw new InvalidOperationException("今の場面の入力でない入力は変えられない");
        var updated = scene.With(next);
        state.Scene = updated;
        return updated;
    }

    /// <summary>変換をやめて、打っている場面に戻る。</summary>
    internal static void StopConverting(CompositionState state, CompositionInput input) => state.Scene = new CompositionScene.Typing(input);

    /// <summary>打った文字がすべて消えたら、入力を終える。</summary>
    internal static void FinishIfEmpty(CompositionState state, CompositionInput input)
    {
        if (input.Text.IsEmpty) Finish(state);
    }

    /// <summary>入力を終える (確定した・取り消した)。</summary>
    internal static void Finish(CompositionState state) => state.Scene = Idle(IsDirect(state));

    /// <summary>パスワード欄に移ったとき、未確定入力と前の欄の文脈を確定せずに捨てる。</summary>
    internal static void CancelPending(CompositionState state)
    {
        Finish(state);
        ForgetLastCommit(state);
        state.Keys = state.Keys.WithoutPending() with { Pressed = [] };
        CompositionOutput.Hide(state.Out);
    }

    /// <summary>フォーカスが変わったときなど。前の入力欄の文脈を持ち越さない。</summary>
    internal static void ResetContext(CompositionState state) => state.Last = state.Last with { Own = null, Correctable = [] };

    /// <summary>直前の語を確定し直さない (キャレットが動いたかもしれない・確定し直した・確定し直せない語を確定した)。</summary>
    internal static void ForgetCorrectable(CompositionState state) => state.Last = state.Last with { Correctable = [] };

    /// <summary>今の未確定入力が、自動では変換してはいけない保護区間か (F9/F10 などの明示指定は除く)。</summary>
    internal static bool IsProtectedInput(CompositionScene.WithInput scene) =>
        scene is CompositionScene.Typing { Input.Text: { Mode: DisplayMode.Auto } text } && CompositionText.HasProtectedTail(text);

    /// <summary>無変換でかなの種類を切り替えるか。保護区間はカタカナに変えない (#1966)。</summary>
    internal static bool NonConvertCyclesKana(CompositionScene.WithInput scene, Config.Settings settings) =>
        settings.NonConvertCyclesKana && !IsProtectedInput(scene);

    /// <summary>
    /// キャレットが動いたかもしれないとき (Meltype を通らなかったキー・クリック)。直前の語は確定し直さない。
    /// かな配列の前置シフトの打ちかけも忘れる (月配列で D を押してクリックした後の J を、お にしない)。
    /// </summary>
    /// <remarks>
    /// キャレットが動いた・アプリが文字を入れた: キャレットの前は自分が確定した語ではないので、読めたらアプリの文字を使う。
    /// 読めなければ前の文字は分からないものとして扱う (消した後・行の先頭に、英単語の前後の空白を足さない)
    /// </remarks>
    internal static void ForgetLastCommit(CompositionState state)
    {
        state.Keys = state.Keys.WithoutPending();
        state.Last = LastCommit.None;
    }
}
