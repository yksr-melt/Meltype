// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Dictionary;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>
/// 出来事 1 つの間の、入力欄への書き込み (<see cref="TextEdit"/>)・変換ボックスの表示・キーをアプリに通すか。
/// 書き込みと表示の文字は区間の並び (<see cref="ComposedText"/>) で受け取り、ここで文字列にする (<see cref="NotationRules.Write"/>)。
/// 入力欄から読んだ文字 (<see cref="Before"/>・<see cref="After"/>) は、設定の句読点を 、。 に戻して渡す (<see cref="NotationRules.Read"/>)。
/// </summary>
internal static class CompositionOutput
{
    private const int MaxCommitted = 256;

    /// <summary>キャレットの前の文字。出来事の前の文字に、この出来事で確定した文字を入れたもの (フロントは確定を入れてから変換中の文字を置く)。</summary>
    public static string? Before(CompositionEnv env) =>
        RawBefore(env) is { } before ? NotationRules.Read(before, env.Settings.Punctuation) : null;

    /// <summary><see cref="Before"/> の、設定の句読点を戻す前の文字 (入力欄の文字のまま)。</summary>
    public static string? RawBefore(CompositionEnv env)
    {
        var before = env.Before;
        if (before is null) return null;
        foreach (var edit in env.Output.Commits) before = before[..^Math.Min(edit.DeleteBefore, before.Length)] + edit.Text;
        return before;
    }

    /// <summary>キャレットの後ろの文字 (設定の句読点を変換ボックスの句読点に読み替えたもの)。</summary>
    public static string? After(CompositionEnv env) => env.After is null ? null : NotationRules.Read(env.After, env.Settings.Punctuation);

    /// <summary>出来事の応答。キーをアプリに通したら (<see cref="PassCurrent"/>) 受け取らなかったことにする。</summary>
    /// <param name="typed">アプリに渡したら文字が入るかもしれないキーか (修飾キーは文字を入れない)。</param>
    public static SessionResult Result(CompositionState state, CompositionEnv env, bool consumed, bool typed = true)
    {
        var output = env.Output;
        consumed &= !output.PassedCurrent;
        if (output.PendingDelete > 0) CompositionOutput.Add(state, output, "");
        // アプリに渡したキーの文字は、確定した文字の続きとしては分からない
        if (!consumed && typed) state.Last = state.Last with { Committed = "" };
        // 操作ガイドを出さない設定では、入力に応じた案内 (手動判定の提案・予測など) だけ。どのフロントもこの表示を受け取る
        var view = (output.View is { } changed ? changed.View : env.Shown) is { } shown ? SessionResult.ForFront(shown, env.Settings.ShowsGuide, env.Settings.NumberKeysSelectCandidates) : null;
        var result = new SessionResult(consumed, output.Commits.ToList(), view);
        // 確定して学習することは、応答を作った後にまとめて学習する (同じ出来事の中では学習した結果を読まない)。
        // ライブ変換の控えは学習する前の答えなので、学習したら捨てる (Shift+Enter で選んだ文節まで確定した後、残りの文節を次の打鍵で学習した答えにする)
        if (output.Learned.Count > 0)
        {
            foreach (var learned in output.Learned) learned.Apply(env.Learning);
            output.Learned.Clear();
            env.LiveCache.Clear();
        }
        return result;
    }

    public static void PassCurrent(CompositionEnv env) => env.Output.PassedCurrent = true;

    public static void Commit(CompositionState state, CompositionEnv env, ComposedText text) => CompositionOutput.Add(state, env.Output, NotationRules.Write(text, env.Settings.Punctuation));

    /// <summary>直前に確定した文字の末尾から、キャレットを count 文字だけ左へ戻す。</summary>
    public static void MoveCaretBackward(CompositionEnv env, int count)
    {
        var commits = env.Output.Commits;
        commits[^1] = commits[^1] with { CaretBack = commits[^1].CaretBack + count };
    }

    /// <summary>
    /// 確定し直し: キャレットの前の count 文字を replacement に置き換えて、続けて今確定した語 (current) を入れる。
    /// 前の文字を消せなかったときに current だけを入れられるように、分けて渡す (Meltype IME など。<see cref="TextEdit"/>)。
    /// </summary>
    public static void ReplaceBackward(CompositionState state, CompositionEnv env, int count, ComposedText replacement, ComposedText current)
    {
        env.Output.PendingDelete += count;
        CompositionOutput.Add(state, env.Output, NotationRules.Write(replacement + current, env.Settings.Punctuation), NotationRules.Write(current, env.Settings.Punctuation));
    }

    /// <summary>
    /// 英数状態で判定中の語 (アプリに通した文字 sent) を消す (日本語と分かったとき)。今のキーも通すところだったなら、通さずに消す数から引く。
    /// 消す文字は、アプリに通した文字で確かめる。
    /// </summary>
    public static void DeleteHeld(CompositionEnv env, string sent)
    {
        var output = env.Output;
        if (output.PassedCurrent && sent.Length > 0) sent = sent[..^1];
        output.PassedCurrent = false;
        output.PendingExpect = sent.Length > 0 ? sent : null;
        output.PendingDelete += sent.Length;
    }

    public static void Show(CompositionEnv env, ComposedView view)
    {
        string Text(ComposedText text) => NotationRules.Write(text, env.Settings.Punctuation);
        env.Output.View = new ShownView(new CompositionView(Text(view.Text), [.. view.Candidates.Select(Text)], view.SelectedIndex, view.Converting, view.Hint,
            view.Clauses?.Select(Text).ToList(), view.SelectedClause, view.Notes, view.Meaning,
            view.Suggestion is { } suggestion ? Text(suggestion) : null, view.Predictions?.Select(Text).ToList(), view.SelectedPrediction, view.Typed,
            view.Committed is { } committed ? Text(committed) : null, view.ContextHint, CaretBack: view.CaretBack, Colors: view.Colors));
    }

    public static void Hide(CompositionEnv env) => env.Output.View = new ShownView(null);

    private static void Add(CompositionState state, EventOutput output, string text, string? current = null)
    {
        string? expect = null;
        var committed = state.Last.Committed;
        if (output.PendingDelete > 0)
        {
            if (output.PendingExpect is { } expected)
            {
                expect = expected;
                output.PendingExpect = null;
                committed = "";
            }
            else if (committed.Length >= output.PendingDelete)
            {
                expect = committed[^output.PendingDelete..];
                committed = committed[..^output.PendingDelete];
            }
            else committed = "";
        }
        output.Commits.Add(new TextEdit(output.PendingDelete, text, expect, output.PendingDelete > 0 ? current : null));
        output.PendingDelete = 0;
        committed += text;
        state.Last = state.Last with { Committed = committed.Length > MaxCommitted ? committed[^MaxCommitted..] : committed };
    }
}

/// <summary>変換ボックスの表示 (<see cref="CompositionView"/>) の、文字を区間の並びで持つ形。<see cref="CompositionOutput.Show"/> が文字列にする。</summary>
internal sealed record ComposedView(
    ComposedText Text,
    IReadOnlyList<ComposedText> Candidates,
    int SelectedIndex,
    bool Converting,
    string Hint,
    IReadOnlyList<ComposedText>? Clauses = null,
    int SelectedClause = -1,
    IReadOnlyList<CandidateNote>? Notes = null,
    string? Meaning = null,
    ComposedText? Suggestion = null,
    IReadOnlyList<ComposedText>? Predictions = null,
    int SelectedPrediction = -1,
    string? Typed = null,
    ComposedText? Committed = null,
    string? ContextHint = null,
    int CaretBack = 0,
    IReadOnlyList<string?>? Colors = null);
