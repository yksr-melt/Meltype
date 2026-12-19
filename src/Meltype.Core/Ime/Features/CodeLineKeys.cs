// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Libraries.CodeText;

namespace Meltype.Ime.Features;

/// <summary>コードの入力欄のキー。仕様は docs/dev/CODE_INPUT.md。</summary>
internal sealed class CodeLineKeys : StatelessMiddleware<SessionCore>
{
    public override TurnOutput Handle(Turn<SessionCore> turn, Next<SessionCore> next)
    {
        if (!turn.Active || turn.Key is not { } key) return next(turn);
        var core = turn.Core;
        var (state, before, settings) = (core.State, core.FieldBefore, core.Settings);
        if (ClosesString(core, key.Ch, key.Modifier, before, settings)) return (core.IsComposing ? core.CommitPending() : SessionCore.Pass) with { Consumed = false };
        return PassesKey(state, key.Ch, key.Modifier, before, CodeLines.KindForKey(state, before, settings), settings) ? core.PassThrough() : next(turn);
    }

    /// <summary>
    /// 文字列を閉じる引用符か。英数のままアプリに通す (打っている途中の日本語は確定する。空の文字列 "" を閉じるときも)。
    /// 変換中の before は、変換中の文字より前 (フロントが渡す)。
    /// </summary>
    private static bool ClosesString(SessionCore core, char? ch, bool modifier, string? before, Settings settings) =>
        CodeLines.CodeInput(core.State) && !core.Direct && !modifier && ch is '"' or '\'' or '`' && before is { } line &&
        CodeLines.CodeLineKind(core.State, line, settings) == LineKind.String && CodeLines.CodeLineKind(core.State, line + ch, settings) == LineKind.Code;

    /// <summary>
    /// コードの行のキーを、変換せずにアプリに通すか。lineKind はキャレットの位置の種類 (コードの入力欄で入力していないときだけ。ほかは null)。
    /// ドキュメントコメントの /// や //! の記号は本文ではないので、日本語の記号 (・ ！) にしない。
    /// 行頭の # の次の !・[ はシバン・属性の記号なので、元のキーをアプリへ渡す (括弧補完もアプリが行う)。
    /// かな入力では記号キーも本文のかなに使う。既存のコメント・文字列の中では指令にしない。
    /// ターミナルの裸の # は既にコードなので例外は不要。コメント本文の # に同じ例外を使うと、本文の記号まで通してしまう。
    /// </summary>
    private static bool PassesKey(ImeSessionState state, char? ch, bool modifier, string? before, LineKind? lineKind, Settings settings)
    {
        if (lineKind == LineKind.Comment && !modifier && before is { } commentLine && ch is { } mark &&
            CodeText.ContinuesSlashCommentMarker(commentLine, mark, settings.InputStyle == InputStyle.Kana)) return true;
        return state.Code is not { JapaneseLine: true } && (lineKind == LineKind.Code ||
            lineKind == LineKind.Comment && !CodeLines.CodeTerminal(state) && !modifier && settings.InputStyle == InputStyle.Romaji && ch is { } hashMark &&
            before is { } hashLine && CodeText.ContinuesHashDirectiveMarker(hashLine, hashMark, settings));
    }
}
