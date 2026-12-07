// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics.CodeAnalysis;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;
using Meltype.Input;

namespace Meltype.Ime;

/// <summary>定型文 (;名前 を Space・Tab で置き換える、入れた直後の Esc で戻す) のキー。</summary>
internal static class SnippetInput
{
    /// <summary>
    /// 何も打っていないときにふつうはアプリに通すが、定型文に使うので受け取るキー: キャレットの前が登録した ;名前 で終わっていたら Space・Tab、
    /// 定型文を入れた直後なら Esc。キャレットの前は、この出来事の入力欄に、アプリに通させた文字を足したもの。
    /// </summary>
    internal static List<int> CapturedKeys(ImeSessionState state, ImeEnv env, ImeEvent e, SessionResult result, Settings settings)
    {
        if (ImeSession.IsComposing(state)) return [];
        var before = e.Field?.Before;
        if (e is ImeEvent.KeyPressed { Key: { Ch: > 0 and < 0x10000 } key } && !result.Consumed) before += (char)key.Ch;
        var keys = new List<int>();
        if (SnippetUsable(state, env, before, settings) && SnippetTrigger.TypedBefore(settings.SnippetMark, before) is { } typed && env.Environment.Snippets.Get(typed[1..]) is not null)
            keys.AddRange([VirtualKeys.Space, VirtualKeys.Tab]);
        if (state.LastSnippet is not null) keys.Add(VirtualKeys.Escape);
        return keys;
    }

    /// <summary>
    /// 定型文 (issue #290)。;名前 の文字はそのままアプリへ渡し、続く Space / Tab で登録した文に置き換える。入れた直後の Esc で、打った ;名前 に戻す。
    /// キャレットの前の文字が分からない・確定した文字を消せない入力欄では使わない。
    /// </summary>
    internal static SessionResult? Snippet(ImeSessionState state, ImeEnv env, int vk, ImeKey key, string? before, Settings settings, (string Text, string Typed)? last)
    {
        if (!SnippetUsable(state, env, before, settings)) return null;
        if (vk == VirtualKeys.Escape && last is { } undo)
            return new SessionResult(true, [new TextEdit(undo.Text.Length, undo.Typed, undo.Text)], null);
        if (vk is VirtualKeys.Space or VirtualKeys.Tab && !key.Shift && SnippetTrigger.TypedBefore(settings.SnippetMark, before) is { } typed &&
            env.Environment.Snippets.Get(typed[1..]) is { } text)
        {
            state.LastSnippet = (text, typed);
            return new SessionResult(true, [new TextEdit(typed.Length, text, typed)], null);
        }
        return key.Ch is > 0 and < 0x10000 && SnippetTrigger.PassesThrough(settings.SnippetMark, before, (char)key.Ch) ? ImeSession.PassThrough(state, env) : null;
    }

    internal static bool SnippetUsable(ImeSessionState state, ImeEnv env, [NotNullWhen(true)] string? before, Settings settings) =>
        before is not null && ImeSession.CanDeleteSurrounding(state) && settings.SnippetMark is [_] && settings.InputStyle != InputStyle.Kana && env.Environment.Snippets.Count > 0;
}
