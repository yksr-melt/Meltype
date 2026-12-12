// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Input;

namespace Meltype.Ime;

/// <summary>コードの入力欄 (コードの行は英数のままアプリに通す。半角/全角 でその行だけ日本語にする)。</summary>
internal static class CodeLines
{
    /// <summary>
    /// フォーカスのある所の種類 (<see cref="FieldKind.Of"/> が読む)。OS がターミナルと知らせてきたら、アプリ別設定の種類が「一般」でなければターミナル。アプリの種類が「コード」なら、ターミナル・エディターと要素の名前から決める。
    /// README.md などの文章のファイルを開いているなら一般。打つと開く補完の一覧 (VS Code など) に移っただけなら null (今までのまま)。
    /// </summary>
    internal static CodeFocus? CodeFocusOf(ImeField field, Settings settings)
    {
        if (field.Traits.Contains(ImeTrait.Terminal))
            return settings.HasGeneralProfile(field.App)
                ? CodeFocus.None
                : CodeFocus.Terminal;
        if (field.App is not { } app || settings.ProfileFor(app) != AppProfile.Code || field.Title is { } title && LineContext.IsDocumentTitle(title)) return CodeFocus.None;
        // UI Automation のフォーカスは一覧の行に移るが、打った文字はエディターに入る
        if (field.Element?.ClassName.Contains("monaco-list-row", StringComparison.Ordinal) == true) return null;
        return LineContext.ClassifyFocus(app, field.Element);
    }

    // ==== ワークアラウンド: ターミナルがキャレットの前の文字を渡さないことへの対処 (#1687) ====
    // 本体は判断を事実だけでするのが原則で、打ったキーから入力欄の中身を推測するのはこの 1 か所だけの例外。
    // 渡さないのはターミナル側の事情 (Windows Terminal の TSF は文書を持たないので空、iTerm2 は日本語を出したあと読めない)。
    // Meltype IME の要求の中で UI Automation で読み直す方法は、待ち合いになるので採らなかった (Windows Terminal の UI Automation は
    // XAML の automation peer で、アプリの UI スレッドで答える。そのスレッドは DLL の中で本体の応答を待って止まっている)。
    // ターミナルが渡すようになったら、FieldSession.Line・LineBefore・TrackLine・TypesText はまとめて消す。状態を足したり、ほかの判断に使い回したりしない。

    /// <summary>
    /// コードの行の判断と変換の文脈に使うキャレットの前。コードの入力欄でキャレットの前が届かない (ターミナルで空のときも) ときだけ、
    /// <see cref="FieldSession.Line"/> を使う (ワークアラウンド)。定型文・確定し直しは本物の文字が要るので、入力欄の文字 (ImeField.Before) を使う。
    /// </summary>
    internal static string? LineBefore(ImeSessionState state, ImeField? field) =>
        CodeInput(state) && field is { } f && (f.Before is null || f.Before.Length == 0 && CodeTerminal(state)) ? state.Field.Line.ToString() : field?.Before;

    internal static void TrackLine(ImeSessionState state, ImeEvent e, SessionResult result)
    {
        if (e is ImeEvent.WithCaret { Caret: var caret } && (caret.FocusEntered || caret.FocusLeft || caret.Moved && !TypesText(caret.PassedKey))) state.Field.Line.Clear();
        foreach (var edit in result.Commits)
        {
            state.Field.Line.Length = Math.Max(0, state.Field.Line.Length - edit.DeleteBefore);
            AppendToLine(state, edit.Text);
        }
        if (e is not ImeEvent.KeyPressed { Key: var key } || result.Consumed) return;
        var vk = key.Vk != 0 ? ToggleShortcut.NormalizeKey(key.Vk) : ImeSession.VirtualKeyOf(key.Ch);
        if (key.Ctrl || key.Alt || key.Command) state.Field.Line.Clear();
        else if (key.Text is { Length: > 0 } text) AppendToLine(state, text);
        else if (key.Ch is >= 0x20 and < 0x10000 && !char.IsControl((char)key.Ch)) AppendToLine(state, ((char)key.Ch).ToString());
        else if (vk == VirtualKeys.Back) state.Field.Line.Length = Math.Max(0, state.Field.Line.Length - 1);
        else if (!VirtualKeys.IsModifier(vk) && !InputModes.IsLockKey(vk)) state.Field.Line.Clear();
    }

    internal static void AppendToLine(ImeSessionState state, string text)
    {
        if (text.LastIndexOf('\n') is var newline and >= 0)
        {
            state.Field.Line.Clear();
            text = text[(newline + 1)..];
        }
        state.Field.Line.Append(text);
        if (state.Field.Line.Length > MaxLine) state.Field.Line.Remove(0, state.Field.Line.Length - MaxLine);
    }

    internal const int MaxLine = 4000;

    /// <summary>アプリに通すと文字が入るキーか (キャレットが動いても、打った文字の後ろに進んだだけ)。null は文字が変わっただけ。</summary>
    internal static bool TypesText(int? vk) =>
        vk is null or VirtualKeys.Back or VirtualKeys.Space or >= 0x30 and <= 0x5A or >= 0x60 and <= 0x6F or >= 0xBA and <= 0xE2;

    public static bool CodeInput(ImeSessionState state) => state.Field.Kind is FieldKind.Code;

    /// <summary>コードの入力欄がターミナルか。</summary>
    public static bool CodeTerminal(ImeSessionState state) => state.Field.Kind is FieldKind.Code { Terminal: true };

    /// <summary>
    /// コードの入力欄で、コードの行を日本語にする (japanese) / 英数に戻す。半角/全角 を押したとき。
    /// コードの行 (コメント・文字列の外) を日本語にしたとき、日本語にしていたのを英数に戻したときに true。
    /// コメント・文字列の中、コードの入力欄でないときは何もせずに false (IME の ON/OFF を切り替える)。
    /// </summary>
    internal static bool SetCodeLine(ImeSessionState state, bool japanese, string? before, Settings settings)
    {
        if (state.Field.Kind is not FieldKind.Code { } code || ImeSession.Direct(state) || CompositionController.IsComposing(state.Field.Composition)) return false;
        if (!japanese)
        {
            if (!code.JapaneseLine) return false;
            state.Field.Kind = code with { JapaneseLine = false };
            Diagnostics.Log.Info("コードの行: 英数に戻す");
            return true;
        }
        if (code.JapaneseLine || CodeLineKind(state, before, settings) != LineKind.Code) return false;
        state.Field.Kind = code with { JapaneseLine = true };
        Diagnostics.Log.Info("コードの行: 日本語で入力 (改行しても続ける。キャレットが別の場所に移るか、もう一度押すまで)");
        return true;
    }

    /// <summary>
    /// 次に打つキーが、コードの行なので英数のままアプリに通るか (入力モードの表示に使う)。
    /// before はキャレットの前。
    /// </summary>
    internal static bool CodeEnglishAt(ImeSessionState state, string? before, Settings settings)
    {
        if (state.Field.Kind is not FieldKind.Code { } code || ImeSession.Direct(state) || CompositionController.IsComposing(state.Field.Composition)) return false;
        return !code.JapaneseLine && CodeLineKind(state, before, settings) == LineKind.Code;
    }

    /// <summary>
    /// キャレットが動いた (passedVk はアプリに通したキー。0 ならクリックなど、control は Ctrl を押していたか)。
    /// 半角/全角 で日本語にしていたら、矢印・Tab・Ctrl の操作・クリックで英数に戻す (Meltype キーボードと同じ。改行では戻さない)。
    /// アプリに通した Esc (vim などの操作に移る) でも戻す。ターミナルは、出力でもキャレットが動くので、キーなしの移動では戻さない。
    /// 仕様と OS ごとの事実は docs/dev/TEXT_ENTRY.md。変更したら同じ PR で更新する。
    /// </summary>
    public static void CaretMoved(ImeSessionState state, int passedVk, bool control)
    {
        if (state.Field.Kind is not FieldKind.Code { JapaneseLine: true }) return;
        var moved = control || passedVk is VirtualKeys.Tab or VirtualKeys.Escape or (>= 0x21 and <= 0x28) or 0x2E || !CodeTerminal(state) && passedVk == 0;
        if (moved) ForgetCodeLine(state);
    }

    /// <summary>コードの行を日本語にしていたのをやめる (キャレットが別の場所に移った・フォーカスが外れた)。</summary>
    public static void ForgetCodeLine(ImeSessionState state)
    {
        if (state.Field.Kind is not FieldKind.Code { JapaneseLine: true } code) return;
        state.Field.Kind = code with { JapaneseLine = false };
        Diagnostics.Log.Info("コードの行: キャレットが別の場所に移ったので英数に戻す");
    }

    /// <summary>キャレットの位置の種類。キャレットの前が分からない入力欄 (周辺文字列を返さないターミナル) はコードの行とする (日本語にするには SetCodeLine)。</summary>
    internal static LineKind CodeLineKind(ImeSessionState state, string? before, Settings settings) => before is null ? LineKind.Code : LineContext.ClassifyText(before, settings, CodeTerminal(state));

    /// <summary>
    /// 文字列を閉じる引用符か。英数のままアプリに通す (打っている途中の日本語は確定する。空の文字列 "" を閉じるときも)。
    /// 変換中の before は、変換中の文字より前 (フロントが渡す)。
    /// </summary>
    internal static bool ClosesString(ImeSessionState state, char? ch, bool modifier, string? before, Settings settings) =>
        CodeInput(state) && !ImeSession.Direct(state) && !modifier && ch is '"' or '\'' or '`' && before is { } line &&
        CodeLineKind(state, line, settings) == LineKind.String && CodeLineKind(state, line + ch, settings) == LineKind.Code;

    /// <summary>
    /// コードの行のキーを、変換せずにアプリに通すか。lineKind はキャレットの位置の種類 (コードの入力欄で入力していないときだけ。ほかは null)。
    /// ドキュメントコメントの /// や //! の記号は本文ではないので、日本語の記号 (・ ！) にしない。
    /// 行頭の # の次の !・[ はシバン・属性の記号なので、元のキーをアプリへ渡す (括弧補完もアプリが行う)。
    /// かな入力では記号キーも本文のかなに使う。既存のコメント・文字列の中では指令にしない。
    /// ターミナルの裸の # は既にコードなので例外は不要。コメント本文の # に同じ例外を使うと、本文の記号まで通してしまう。
    /// </summary>
    internal static bool PassesKey(ImeSessionState state, char? ch, bool modifier, string? before, LineKind? lineKind, Settings settings)
    {
        if (lineKind == LineKind.Comment && !modifier && before is { } commentLine && ch is { } mark &&
            LineContext.ContinuesSlashCommentMarker(commentLine, mark, settings.InputStyle == InputStyle.Kana)) return true;
        return state.Field.Kind is not FieldKind.Code { JapaneseLine: true } && (lineKind == LineKind.Code ||
            lineKind == LineKind.Comment && !CodeTerminal(state) && !modifier && settings.InputStyle == InputStyle.Romaji && ch is { } hashMark &&
            before is { } hashLine && LineContext.ContinuesHashDirectiveMarker(hashLine, hashMark, settings));
    }
}
