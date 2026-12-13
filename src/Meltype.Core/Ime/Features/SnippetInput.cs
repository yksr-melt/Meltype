// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics.CodeAnalysis;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;
using Meltype.Input;

namespace Meltype.Ime.Features;

/// <summary>
/// 定型文 (issue #290)。;名前 の文字はそのままアプリへ渡し、続く Space / Tab で登録した文に置き換える。入れた直後の Esc で、打った ;名前 に戻す。
/// キャレットの前の文字が分からない・確定した文字を消せない入力欄では使わない。
/// </summary>
internal sealed class SnippetInput : ISessionFeature
{
    /// <summary>入れた直後の Esc だけで戻す。キーを押す・キャレットが動いたら、戻せなくする。</summary>
    public void Begin(ImeSessionState state, ImeEnv env, SessionTurn turn)
    {
        state.Snippet.Undoable = state.Snippet.Last;
        if (turn.Event is ImeEvent.KeyPressed or ImeEvent.WithCaret { Caret.Moved: true }) state.Snippet.Last = null;
    }

    public Handled? Key(ImeSessionState state, ImeEnv env, SessionTurn turn, ImeKey key, int vk)
    {
        // 定型文に使う文字は、確定済みの文字 (入力欄の文字。ImeField.Before) で探す
        var before = turn.Event.Field?.Before;
        var settings = env.App;
        if (ImeSession.IsComposing(state) || key.Ctrl || key.Alt || key.Command || !SnippetUsable(state, env, before, settings)) return null;
        if (vk == VirtualKeys.Escape && state.Snippet.Undoable is { } undo)
            return new SessionResult(true, [new TextEdit(undo.Text.Length, undo.Typed, undo.Text)], null);
        if (vk is VirtualKeys.Space or VirtualKeys.Tab && !key.Shift && SnippetTrigger.TypedBefore(settings.SnippetMark, before) is { } typed &&
            env.Environment.Snippets.Get(typed[1..]) is { } text)
        {
            state.Snippet.Last = (text, typed);
            return new SessionResult(true, [new TextEdit(typed.Length, text, typed)], null);
        }
        if (key.Ch is > 0 and < 0x10000 && SnippetTrigger.PassesThrough(settings.SnippetMark, before, (char)key.Ch)) return ImeSession.PassThrough(state, env);
        return null;
    }

    /// <summary>
    /// 何も打っていないときにふつうはアプリに通すが、定型文に使うので受け取るキー: キャレットの前が登録した ;名前 で終わっていたら Space・Tab、
    /// 定型文を入れた直後なら Esc。キャレットの前は、この出来事の入力欄に、アプリに通させた文字を足したもの。
    /// </summary>
    public IEnumerable<int> CapturedKeys(ImeSessionState state, ImeEnv env, SessionTurn turn, SessionResult result)
    {
        if (ImeSession.IsComposing(state)) return [];
        var settings = env.App;
        var e = turn.Event;
        var before = e.Field?.Before;
        if (e is ImeEvent.KeyPressed { Key: { Ch: > 0 and < 0x10000 } key } && !result.Consumed) before += (char)key.Ch;
        var keys = new List<int>();
        if (SnippetUsable(state, env, before, settings) && SnippetTrigger.TypedBefore(settings.SnippetMark, before) is { } typed && env.Environment.Snippets.Get(typed[1..]) is not null)
            keys.AddRange([VirtualKeys.Space, VirtualKeys.Tab]);
        if (state.Snippet.Last is not null) keys.Add(VirtualKeys.Escape);
        return keys;
    }

    public void Forget(ImeSessionState state) => state.Snippet.Last = null;

    private static bool SnippetUsable(ImeSessionState state, ImeEnv env, [NotNullWhen(true)] string? before, Settings settings) =>
        before is not null && ImeSession.CanDeleteSurrounding(state) && settings.SnippetMark is [_] && settings.InputStyle != InputStyle.Kana && env.Environment.Snippets.Count > 0;
}

/// <summary><see cref="SnippetInput"/> の状態。</summary>
internal sealed class SnippetState
{
    /// <summary>直前に入れた定型文と、打った ;名前。</summary>
    public (string Text, string Typed)? Last;

    /// <summary>この出来事の Esc で戻せる定型文 (出来事の前の <see cref="Last"/>)。</summary>
    public (string Text, string Typed)? Undoable;
}
