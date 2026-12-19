// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype.Ime.Features;

/// <summary>
/// キーを送って文字を入れるフロント (Meltype キーボード) が貼り付けで入れる確定: アプリ別設定の「確定した文字の入れ方」(Qt のアプリは既定で貼り付け) と、
/// 改行を含む文 (改行を Enter として送ると、チャットでは途中で送信される)。照合 (RecommitCheck) で書き換えた確定の文字で改行を見るので、照合より前に置く。
/// </summary>
internal sealed class PasteCommits : StatelessMiddleware<SessionCore>
{
    public override TurnOutput Handle(Turn<SessionCore> turn, Next<SessionCore> next)
    {
        var output = next(turn);
        var result = output.Result;
        if (result.Commits.Count == 0) return output;
        var field = turn.Core.State.Field;
        var paste = PastePolicy.ShouldPaste(turn.Core.Settings, field?.App, PastePolicy.IsQtWindowClass(field?.WindowClass));
        return output with { Result = result with { Commits = result.Commits.Select(edit => edit with { Paste = paste || edit.Text.Contains('\n') }).ToList() } };
    }
}
