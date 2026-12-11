// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text;
using Meltype.Composition;
using Meltype.Conversion.Utility;
using Meltype.Input;

namespace Meltype.Ime;

/// <summary>
/// プラグイン (<see cref="PluginHost"/>) の onKey・onCommit・meltype.hint・説明の keys を、入力欄の出来事の処理の前後に入れる。
/// onKey・onCommit は、許可 input のあるプラグインだけを、<see cref="ImeHost"/> が読ませてよいと決めた入力欄で呼ぶ。
/// </summary>
internal static class PluginHooks
{
    /// <summary>
    /// 出来事 e を respond で処理する。押したキーは先に onKey に渡し、返した動きで処理を置き換える。
    /// 処理した後、確定する文字を onCommit で書き換え、変換中の表示の案内の行の先頭に meltype.hint を出し、keys を受け取るキーに足す。
    /// </summary>
    /// <param name="composing">変換中の文字 (onKey に渡す)。</param>
    /// <param name="paste">プラグインが入れる文字を、貼り付けで入れるか (アプリ別設定の「確定した文字の入れ方」)。</param>
    public static ImeOutput Handle(PluginHost plugins, ImeEvent e, string composing, bool paste, Func<ImeEvent, ImeOutput> respond)
    {
        var output = e is ImeEvent.KeyPressed { Key: var key } && plugins.HooksKeys && Input(key, composing) is { } input && plugins.Key(input) is { } action
            ? Apply(e, action, paste, respond)
            : respond(e);
        return Finish(plugins, output);
    }

    /// <summary>onKey が返した動きで、押したキーの処理を置き換える。キーはアプリに通さない。</summary>
    private static ImeOutput Apply(ImeEvent e, PluginKeyAction action, bool paste, Func<ImeEvent, ImeOutput> respond)
    {
        if (action.Keys is { } keys)
        {
            // 1 文字ずつ打ったことにする。本体が受け取らなかった文字 (英数のときなど) は、アプリに通す代わりに確定する。
            // 続けて通した文字は 1 つの確定にする (onCommit を 1 回だけ呼ぶ)
            ImeOutput? last = null;
            var commits = new List<TextEdit>();
            var passed = new StringBuilder();
            foreach (var rune in keys.EnumerateRunes())
            {
                var c = rune.Value;
                // 入力欄の中身は押したときのもの。2 文字目からは、本体が覚えている入力欄のまま打つ
                last = respond(new ImeEvent.KeyPressed(new ImeKey { Vk = ImeSession.VirtualKeyOf(c), Ch = c, Shift = c is >= 'A' and <= 'Z' })
                {
                    Version = e.Version,
                    Instance = e.Instance,
                    Field = last is null ? e.Field : null,
                    ImeOpen = last is null ? e.ImeOpen : null,
                });
                if (last.Result.Commits.Count > 0) Flush();
                commits.AddRange(last.Result.Commits);
                if (!last.Result.Consumed) passed.Append(rune);
            }
            Flush();
            return last! with { Result = last.Result with { Consumed = true, Commits = commits } };

            void Flush()
            {
                if (passed.Length > 0) commits.Add(new TextEdit(0, passed.ToString(), Paste: paste));
                passed.Clear();
            }
        }
        // insert は変換中の文字を確定してから入れる。false (Ignore) は何もしない
        ImeEvent replaced = action.Insert is null
            ? new ImeEvent.StateRequested { Version = e.Version, Instance = e.Instance, Field = e.Field, ImeOpen = e.ImeOpen }
            : new ImeEvent.CommitRequested { Version = e.Version, Instance = e.Instance, Field = e.Field, ImeOpen = e.ImeOpen };
        var output = respond(replaced);
        IReadOnlyList<TextEdit> inserted = action.Insert is { } text ? [.. output.Result.Commits, new TextEdit(0, text, Paste: paste || text.Contains('\n'))] : output.Result.Commits;
        return output with { Result = output.Result with { Consumed = true, Commits = inserted } };
    }

    private static ImeOutput Finish(PluginHost plugins, ImeOutput output)
    {
        var result = output.Result;
        // 確定し直し (DeleteBefore) とキャレットを戻す確定 (括弧の組) は、書き換えると消す文字・戻す位置がずれるので渡さない
        if (result.Commits.Any(Rewritable))
            result = result with { Commits = [.. result.Commits.Select(edit => Rewritable(edit) && plugins.Commit(edit.Text) is { } text ? edit with { Text = text, Paste = edit.Paste || text.Contains('\n') } : edit)] };
        if (plugins.Hint is { } hint && result.View is { } view)
            result = result with { View = view with { Hint = view.Hint.Length > 0 ? $"{hint}　{view.Hint}" : hint } };
        var state = output.State;
        if (state.HandlesInput && plugins.Keys.Count > 0)
        {
            var keys = plugins.Keys.Select(k => new ImeShortcut(k.Vk,
                (int)((k.Shift ? ShortcutModifiers.Shift : 0) | (k.Ctrl ? ShortcutModifiers.Control : 0) | (k.Alt ? ShortcutModifiers.Alt : 0) | (k.Win ? ShortcutModifiers.Win : 0))));
            state = state with { Capture = state.Capture with { Shortcuts = [.. state.Capture.Shortcuts.Concat(keys).Distinct()] } };
        }
        return new(state, result);
    }

    private static bool Rewritable(TextEdit edit) => edit is { DeleteBefore: 0, CaretBack: 0, Text.Length: > 0 };

    /// <summary>onKey に渡すキー。修飾キーだけの押下と、名前の無いキーは渡さない (null)。</summary>
    private static PluginKey? Input(ImeKey key, string composing)
    {
        var vk = key.Vk != 0 ? ToggleShortcut.NormalizeKey(key.Vk) : ImeSession.VirtualKeyOf(key.Ch);
        if (VirtualKeys.IsModifier(vk)) return null;
        var name = key.Text ?? (!key.Ctrl && !key.Alt && !key.Command && Printable(key.Ch) ? char.ConvertFromUtf32(key.Ch) : Name(vk, key.Ch));
        return name is null ? null : new PluginKey(name, key.Shift, key.Ctrl, key.Alt, key.Command, composing);
    }

    /// <summary>キーの名前 (ブラウザーの KeyboardEvent.key と同じ)。英字は Ctrl などと一緒でも小文字。</summary>
    private static string? Name(int vk, int ch) => vk switch
    {
        >= 'A' and <= 'Z' => ((char)(vk + 0x20)).ToString(),
        >= '0' and <= '9' => ((char)vk).ToString(),
        VirtualKeys.Space => " ",
        VirtualKeys.Return => "Enter",
        VirtualKeys.Back => "Backspace",
        VirtualKeys.Tab => "Tab",
        VirtualKeys.Escape => "Escape",
        VirtualKeys.Delete => "Delete",
        VirtualKeys.Left => "ArrowLeft",
        VirtualKeys.Right => "ArrowRight",
        VirtualKeys.Up => "ArrowUp",
        VirtualKeys.Down => "ArrowDown",
        VirtualKeys.Home => "Home",
        VirtualKeys.End => "End",
        VirtualKeys.PageUp => "PageUp",
        VirtualKeys.PageDown => "PageDown",
        >= 0x70 and <= VirtualKeys.F24 => $"F{vk - 0x6F}",
        _ => Printable(ch) ? char.ConvertFromUtf32(ch) : null,
    };

    private static bool Printable(int ch) => ch >= 0x20 && ch != 0x7F && Rune.IsValid(ch) && !Rune.IsControl(new Rune(ch));
}
