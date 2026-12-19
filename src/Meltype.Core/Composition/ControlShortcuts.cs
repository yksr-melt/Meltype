// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Input;

namespace Meltype.Composition;

/// <summary>入力中の Ctrl + キーの割り当て (組み込み・ATOK 風・macOS 風・設定「Control キーの割り当て」)。</summary>
internal static class ControlShortcuts
{
    /// <summary>
    /// 変換ボックスに入力中の Ctrl + キー。割り当てのあるキーは読み替えたキーを返す (Ctrl+U/I/O/P はかな・英字の切り替え、Ctrl+H は BackSpace)。
    /// その場で処理した (文節の長さを変えた・確定した・確定してアプリに通した) なら null。
    /// </summary>
    internal static int? Translate(CompositionState state, CompositionScene.WithInput withInput, CompositionEnv env, KeyPress pressed)
    {
        var vk = pressed.Vk;
        var converting = withInput as CompositionScene.Converting;
        // 設定「Control キーの割り当て」が ATOK 風: Ctrl + K / L で文節の長さを変える。変換中だけ (Shift + ← → と同じ。issue #599)
        if (converting is not null && env.Settings.ControlKeys == Config.ControlKeyLayout.Atok && vk is 'K' or 'L')
        {
            CompositionLifecycle.Update(state, converting, ClauseResize.Resize(converting.Input, converting.Conversion, env, vk == 'L' ? +1 : -1));
            return null;
        }
        // 設定「Control キーの割り当て」: 組み込みの割り当てより先に見る (issue #63・#209)
        if (BoundControlKey(env, vk) is { } bound)
        {
            vk = bound switch
            {
                ControlKeyTarget.Key key => key.Vk,
                ControlKeyTarget.HalfWidth => HalfWidthKey(withInput, env),
                _ => throw new System.Diagnostics.UnreachableException(),
            };
        }
        // 設定「Control キーの割り当て」が macOS 風: 組み込みの Ctrl+U/I/O/P/H より先に見る (issue #643)
        else if (env.Settings.ControlKeys == Config.ControlKeyLayout.Mac && MacControlShortcut(vk, pressed.Ch) is { } mac)
        {
            if (mac is ResizeExtend or ResizeShrink)
            {
                if (converting is not null) CompositionLifecycle.Update(state, converting, ClauseResize.Resize(converting.Input, converting.Conversion, env, mac == ResizeExtend ? +1 : -1));
                return null;
            }
            vk = mac;
        }
        else if (ControlShortcut(vk) is { } function)
        {
            // Ctrl+U/I/O/P: F6/F7/F10/F9 と同じ (ATOK と同じ割り当て。続けて押すと大文字・小文字も切り替わる)。Ctrl+H は BackSpace。
            vk = function;
        }
        else if (vk == VirtualKeys.Return)
        {
            // 変換中の Ctrl+Enter (送信のショートカット) は確定だけを行う。キーはアプリへ渡さない。
            // 渡すと、アプリが確定を反映する前に送信してしまい、確定した文字が欠けた内容が送られる
            // (X のリプライで「田所工事」と「田所工事だよ」が二重に投稿された)。日本語 IME の通例どおり、
            // 変換中の Enter は確定、送信は次の Enter にする。
            CompositionCommit.Commit(state, withInput, env);
            return null;
        }
        else
        {
            // ほかのショートカット (Ctrl+C・Ctrl+Z …) は、確定してから Ctrl と一緒にアプリへ送る。
            CompositionCommit.Commit(state, withInput, env);
            CompositionOutput.PassCurrent(env);
            return null;
        }
        return vk;
    }

    private const int ResizeExtend = 0x7FFF0001, ResizeShrink = 0x7FFF0002;

    /// <summary>
    /// 設定「Control キーの割り当て」が macOS 風のときの割り当て。J K L = ひらがな / カタカナ / 全角英字、H D = 1 文字消す、
    /// N P = 次 / 前の候補、B F A E = カーソル移動、O I = 文節を伸ばす / 縮める。
    /// </summary>
    private static int? MacControlShortcut(int vk, char? ch = null) => vk switch
    {
        // 配列によって同じ仮想キーが = などになるので、記号は実際の文字で見る。
        _ when ch is ';' or ':' => VirtualKeys.F10,
        'J' => VirtualKeys.F6,
        'K' => VirtualKeys.F7,
        'L' => VirtualKeys.F9,
        'H' => VirtualKeys.Back,
        'D' => 0x2E,
        'N' => VirtualKeys.Down,
        'P' => VirtualKeys.Up,
        'B' => VirtualKeys.Left,
        'F' => VirtualKeys.Right,
        'A' => 0x24,
        'E' => 0x23,
        'O' => ResizeExtend,
        'I' => ResizeShrink,
        _ => null,
    };

    private static int HalfWidthKey(CompositionScene.WithInput scene, CompositionEnv env)
    {
        var shown = scene is CompositionScene.Converting { Conversion.SelectedClause: var selected }
            ? selected.Text : LiveConversion.CurrentDisplay(scene.Input.Text, env, final: false);
        // 半角カタカナにある記号 (。「」、・) もかなとして見る。見ないと、句読点を含むかな (そうですね。) が半角英数 (soudesune.) になる
        return shown.Length > 0 && shown.All(c => Libraries.Chars.KanaChars.IsHiraganaOrLongMark(c) ||
            Libraries.Chars.KanaChars.IsKatakana(c) || c is '。' or '「' or '」' or '、' or '・' or >= '｡' and <= 'ﾟ') ? VirtualKeys.F8 : VirtualKeys.F10;
    }

    /// <summary>設定「Control キーの割り当て」(T=F6;Y=F7 …) で、Control + vk に割り当てた働き。無ければ null。</summary>
    private static ControlKeyTarget? BoundControlKey(CompositionEnv env, int vk)
    {
        var text = env.Settings.ControlKeyBindings;
        if (string.IsNullOrWhiteSpace(text)) return null;
        return ControlKeyBindingParser.Parse(text).TryGetValue(vk, out var key) ? key : null;
    }

    /// <summary>
    /// 入力中に Ctrl と一緒に押すと、変換ボックスで使うキー (設定「Control キーの割り当て」による。HandleKey の Ctrl の処理と同じ順に見る)。
    /// 入力していなければ空。ほかの Ctrl のキーは、確定してアプリへ送る。
    /// </summary>
    internal static IReadOnlyList<int> ComposingControlKeys(CompositionState state, CompositionEnv env)
    {
        if (state.Scene is not CompositionScene.WithInput) return [];
        // Ctrl+Enter は本体で確定し、チャットの送信キーをアプリに渡さない (#1618)。
        var keys = new HashSet<int> { VirtualKeys.Return };
        if (CompositionLifecycle.IsConverting(state) && env.Settings.ControlKeys == Config.ControlKeyLayout.Atok) keys.UnionWith(['K', 'L']);
        if (!string.IsNullOrWhiteSpace(env.Settings.ControlKeyBindings)) keys.UnionWith(ControlKeyBindingParser.Parse(env.Settings.ControlKeyBindings).Keys);
        for (var vk = 'A'; vk <= 'Z'; vk++)
        {
            if ((env.Settings.ControlKeys == Config.ControlKeyLayout.Mac ? MacControlShortcut(vk) : null) is not null || ControlShortcut(vk) is not null) keys.Add(vk);
        }
        return [.. keys.Order()];
    }

    /// <summary>入力中の Ctrl+英字で、ほかのキーと同じ働きをするもの (U ひらがな / I カタカナ / O 半角英数 / P 全角英数 / H BackSpace)。</summary>
    private static int? ControlShortcut(int vk) => vk switch
    {
        'U' => VirtualKeys.F6,
        'I' => VirtualKeys.F7,
        'O' => VirtualKeys.F10,
        'P' => VirtualKeys.F9,
        // Ctrl+H は BackSpace (Microsoft IME と同じ。ホームポジションのまま消せる: issue #150)
        'H' => VirtualKeys.Back,
        _ => null,
    };
}
