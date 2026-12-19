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
/// 入力モードを切り替えるキー (ModeKeys) より前に置くので、切り替えキーに登録したキーは処理しない。
/// 受け取るキーを、Alt・モードのキーが処理を終えた出来事でも返すため、それらより前に置く。
/// </summary>
internal sealed class SnippetInput : SessionMiddleware<SnippetInput.State, SessionCore>
{
    /// <summary>直前に入れた定型文と、打った ;名前。</summary>
    internal sealed record State((string Text, string Typed)? Last);

    public override State Initial { get; } = new(Last: null);

    public override (State, TurnOutput) Handle(State state, Turn<SessionCore> turn, Next<SessionCore> next)
    {
        // 入れた直後の Esc だけで戻す。キーを押す・キャレットが動いたら、戻せなくする
        var undoable = state.Last;
        if (turn.Event is ImeEvent.KeyPressed or ImeEvent.WithCaret { Caret.Moved: true }) state = state with { Last = null };
        var core = turn.Core;
        TurnOutput output;
        if (turn.Active && turn.Key is { Modifier: false } key && !core.IsComposing && !IsToggleShortcut(key, core.Settings) &&
            Snippet(core, key, turn.Event.Field?.Before, undoable) is var (inserted, result))
        {
            if (inserted is not null) state = state with { Last = inserted };
            output = result;
        }
        else output = next(turn);
        return (state, output with { CapturedKeys = [.. output.CapturedKeys, .. CapturedKeys(state, core, turn.Event, output.Result)] });
    }

    // 入力モード切り替えキーは、定型文のキー (Space・Tab・Esc) と同じでも切り替えに使う
    private static bool IsToggleShortcut(SessionKey key, Settings settings) =>
        settings.EffectiveToggleShortcuts.Any(shortcut => shortcut.Matches(key.Vk, InputModes.Modifiers(key.Key)));

    private static TextEdit Expand(string typed, string text)
    {
        if (!text.Contains("$0", StringComparison.Ordinal)) return new TextEdit(typed.Length, text, typed);
        var result = new System.Text.StringBuilder(text.Length);
        int? caret = null;
        for (var i = 0; i < text.Length; i++)
        {
            // 最初の $0 だけが位置指定。$$0 は文字どおりの $0。
            if (text.AsSpan(i).StartsWith("$$0", StringComparison.Ordinal))
            {
                result.Append("$0");
                i += 2;
            }
            else if (caret is null && text.AsSpan(i).StartsWith("$0", StringComparison.Ordinal))
            {
                caret = result.Length;
                i++;
            }
            else result.Append(text[i]);
        }
        return new TextEdit(typed.Length, result.ToString(), typed, CaretBack: result.Length - (caret ?? result.Length));
    }

    /// <summary>処理したら、入れた定型文 (入れていなければ null) と結果。ほかのキーなら null。</summary>
    private static ((string Text, string Typed)? Inserted, SessionResult Result)? Snippet(SessionCore core, SessionKey key, string? before, (string Text, string Typed)? last)
    {
        var settings = core.Settings;
        if (!SnippetUsable(core, before)) return null;
        if (key.Vk == VirtualKeys.Escape && last is { } undo)
            return (null, new SessionResult(true, [new TextEdit(undo.Text.Length, undo.Typed, undo.Text)], null));
        if (key.Vk is VirtualKeys.Space or VirtualKeys.Tab && !key.Key.Shift && SnippetTrigger.TypedBefore(settings.SnippetMark, before) is { } typed &&
            core.Env.Environment.Snippets.Get(typed[1..]) is { } text)
        {
            var edit = Expand(typed, text);
            // 途中に戻した場合、Esc で全文の長さだけ後退すると定型文の前まで消してしまう。
            return (edit.CaretBack == 0 ? (edit.Text, typed) : null, new SessionResult(true, [edit], null));
        }
        return key.Key.Ch is > 0 and < 0x10000 && SnippetTrigger.PassesThrough(settings.SnippetMark, before, (char)key.Key.Ch)
            ? (null, core.PassThrough())
            : null;
    }

    /// <summary>
    /// 何も打っていないときにふつうはアプリに通すが、定型文に使うので受け取るキー: キャレットの前が登録した ;名前 で終わっていたら Space・Tab、
    /// 定型文を入れた直後なら Esc。キャレットの前は、この出来事の入力欄に、アプリに通させた文字を足したもの。
    /// </summary>
    private static List<int> CapturedKeys(State state, SessionCore core, ImeEvent e, SessionResult result)
    {
        if (core.IsComposing) return [];
        var before = e.Field?.Before;
        if (e is ImeEvent.KeyPressed { Key: { Ch: > 0 and < 0x10000 } key } && !result.Consumed) before += (char)key.Ch;
        var keys = new List<int>();
        if (SnippetUsable(core, before) && SnippetTrigger.TypedBefore(core.Settings.SnippetMark, before) is { } typed && core.Env.Environment.Snippets.Get(typed[1..]) is not null)
            keys.AddRange([VirtualKeys.Space, VirtualKeys.Tab]);
        if (state.Last is not null) keys.Add(VirtualKeys.Escape);
        return keys;
    }

    private static bool SnippetUsable(SessionCore core, [NotNullWhen(true)] string? before) =>
        before is not null && core.CanDeleteSurrounding && core.Settings.SnippetMark is [_] && core.Settings.InputStyle != InputStyle.Kana &&
        core.Env.Environment.Snippets.Count > 0;
}
