// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Ime.Features;

namespace Meltype.Ime;

/// <summary>
/// 1 つの入力欄。出来事ごとに、入力欄の事実をコア機能 (<see cref="SessionCore"/>) に反映してから、ミドルウェア (<see cref="Pipeline"/>) を登録順に呼ぶ。
/// 入力欄の事実 (アプリ・性質) は、出来事に付いてきた最後のものを使う。
/// </summary>
internal static class ImeSession
{
    /// <summary>
    /// 出来事を処理するミドルウェア。登録順に呼ぶ。並びの理由:
    /// ゲームは入力欄ごとのモードより前 (ゲームに入ったときの英数を先に決める)。
    /// 入力欄ごとのモード・照合・貼り付けは、Alt・定型文・モードのキーより前 (それらが処理を終えた出来事でも、切り替えを覚える・確定を照合する)。
    /// 貼り付けは照合より前 (照合で書き換えた確定の文字で改行を見る)。キーの正規化は、キーを読むミドルウェアより前。
    /// </summary>
    internal static readonly SessionPipeline<SessionCore> Pipeline = new(
    [
        new GameChat(), new FieldModeMemory(), new PasteCommits(), new RecommitCheck(), new KeyNormalization(), new SnippetInput(), new AltKeys(), new ModeKeys(),
        new CharacterPassThrough(), new ComposeKeyFacts(), new CodeLineKeys(), new SigilWords(),
    ], SessionCore.Dispatch);

    /// <summary>入力欄 1 つ分の状態を作る。</summary>
    public static ImeSessionState Create(ImeEnv env)
    {
        env.UserDictionary?.Refresh();
        return new ImeSessionState { UserDictionaryCheckedMs = env.NowMs, Features = Pipeline.NewStates() };
    }

    /// <summary>
    /// 入力欄の本体を作らない出来事に、フロントに返す状態を作る。使い捨ての本体で出来事を処理し、確定や表示は返さない。
    /// キャレットの知らせ以外の出来事 (キー・モードの切り替え・確定の依頼など) は、使い捨ての本体の変換ボックスを動かさないように、状態の問い合わせとして処理する。
    /// </summary>
    public static ImeOutput Probe(ImeEnv env, ImeEvent e, long rev)
    {
        var state = new ImeSessionState { UserDictionaryCheckedMs = env.NowMs, Features = Pipeline.NewStates() };
        var asked = e is ImeEvent.WithCaret ? e : new ImeEvent.StateRequested { Version = e.Version, Instance = e.Instance, Field = e.Field, ImeOpen = e.ImeOpen };
        return Handle(state, env, asked, rev) with { Result = SessionCore.Pass };
    }

    public static void Close(ImeSessionState state, ImeEnv env, ImeField? field = null)
    {
        field ??= state.Field;
        if (!CompositionController.IsComposing(state.Composition) || ImeFields.IsPassword(field)) return;
        state.Field = field;
        if (ImeFields.ForbidsLearning(field)) CompositionController.MarkPrivate(state.Composition);
        new SessionCore(state, ForField(state, env), before: null).CommitPending();
    }

    public static ImeOutput Handle(ImeSessionState state, ImeEnv env, ImeEvent e, long rev)
    {
        var field = e.Field ?? state.Field;
        // 変換中はキャレットの後ろの文字が変わらないので、変換中の文字が無いときに読んだ後ろの文字を使い続ける。
        // Firefox (IBus) は、変換中の後ろの文字を、反映の遅れた入力欄の文字から最新の変換中の文字の長さだけ除いて作るので、
        // 変換中の文字が縮むと前の変換中の文字の末尾が残る (UIのすbet → UIのすべて で t が残り、英単語の前後のスペースが入った。#3165)
        if (e.Field is { Composing: true } && state.Field is { } previous) field = e.Field with { After = previous.After };
        if (ImeFields.ForbidsLearning(field)) CompositionController.MarkPrivate(state.Composition);
        if (ImeFields.IsPassword(field)) return HandlePassword(state, env, e, rev);
        state.Field = field;
        env = ForField(state, env);
        var active = ImeFields.IsActive(env.Environment, env.Settings, state.Field);
        SessionCore.ApplyFacts(state, e, env.App);
        var core = new SessionCore(state, env, CodeLines.LineBefore(state, e.Field));
        var output = Pipeline.Run(state.Features, new Turn<SessionCore>(e, core) { Active = active });
        CodeLines.TrackLine(state, e, output.Result);
        return new(core.StateAfter(e, active, output, rev), output.Result);
    }

    /// <summary>パスワード欄に入った・パスワード欄の出来事。受け持たずに、前の入力と入力欄の中身を捨てる。</summary>
    private static ImeOutput HandlePassword(ImeSessionState state, ImeEnv env, ImeEvent e, long rev)
    {
        if (!ImeFields.IsPassword(state.Field))
        {
            new SessionCore(state, env, before: null).CancelPending();
            state.Features = Pipeline.NewStates();
            state.ListedPredictions = false;
            state.UnreadableCode = false;
            state.Line.Clear();
            // 秘密欄の周辺文字列や選択範囲をセッションに残さない。
            state.Field = new ImeField { Traits = [ImeTrait.Password] };
        }
        if (e.ImeOpen is { } open) CompositionController.SetDirect(state.Composition, !open);
        var core = new SessionCore(state, ForField(state, env), before: null);
        return new(core.StateAfter(e, active: false, SessionCore.Pass, rev), SessionCore.Pass);
    }

    /// <summary>入力欄 (state.Field) のアプリの設定を入れた env。</summary>
    private static ImeEnv ForField(ImeSessionState state, ImeEnv env) => env with { App = env.Settings.ForApp(state.Field?.App) };
}
