// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Config;

namespace Meltype.Ime.Features;

/// <summary>
/// キーを送って文字を入れるフロント (Meltype キーボード) が貼り付けで入れる確定: アプリ別設定の「確定した文字の入れ方」(Qt のアプリは既定で貼り付け) と、
/// 改行を含む文 (改行を Enter として送ると、チャットでは途中で送信される)。
/// </summary>
internal sealed class PasteCommits : ISessionFeature
{
    public SessionResult MapResult(ImeSessionState state, ImeEnv env, SessionTurn turn, SessionResult result)
    {
        if (result.Commits.Count == 0) return result;
        var paste = PastePolicy.ShouldPaste(env.App, state.Field?.App, PastePolicy.IsQtWindowClass(state.Field?.WindowClass));
        return result with { Commits = result.Commits.Select(edit => edit with { Paste = paste || edit.Text.Contains('\n') }).ToList() };
    }
}
