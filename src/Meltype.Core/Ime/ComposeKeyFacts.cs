// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Input;

namespace Meltype.Ime;

/// <summary>
/// 変換ボックスに渡すキー (コードの行・/command でアプリに通すキーを含む) の前後で、コア機能の状態を合わせる。
/// 前: 英数で英語と判定した語の続きを終える文字 (英数字・@・_ でない文字) なら、語の続きをやめる。
/// 後: アプリに通したキーで、コードの行の日本語を英数に戻す (修飾キーの押下だけではキャレットは動かない)。
/// </summary>
internal sealed class ComposeKeyFacts : StatelessMiddleware<SessionCore>
{
    public override TurnOutput Handle(Turn<SessionCore> turn, Next<SessionCore> next)
    {
        if (!turn.Active || turn.Key is not { } key) return next(turn);
        turn.Core.LeaveEnglishWordAt(key.Ch);
        var output = next(turn);
        if (!output.Result.Consumed && !VirtualKeys.IsModifier(key.Vk)) CodeLines.CaretMoved(turn.Core.State, key.Vk, key.Key.Ctrl);
        return output;
    }
}
