// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using System.Text;
using Meltype.Composition;

namespace Meltype.Ime.Features;

/// <summary>変換ボックスに入れずに、未確定の内容を確定してからアプリに通す文字 (複数のスカラーの文字・結合文字・補助面の文字) と不正な文字。</summary>
internal sealed class CharacterPassThrough : StatelessMiddleware<SessionCore>
{
    public override TurnOutput Handle(Turn<SessionCore> turn, Next<SessionCore> next) =>
        turn.Active && turn.Key is { Key: var key } && Passes(turn.Core, key) is { } passed ? passed : next(turn);

    private static SessionResult? Passes(SessionCore core, ImeKey key)
    {
        // 複数のスカラーの文字 (アプリが元のイベントで入れる): 先頭が結合文字なら直前の文字につなげて確定する
        if (key.Text is { Length: > 0 } text && Rune.DecodeFromUtf16(text, out var first, out _) == System.Buffers.OperationStatus.Done)
        {
            return IsCombining(first)
                ? core.CommitCombiningForPassThrough(preserveLatinRaw: first.Value is >= 0x0300 and <= 0x036F)
                : core.CommitForPassThrough();
        }
        // 不正な Unicode (負数・単独サロゲート・上限超過) は、状態を変えずにアプリへそのまま渡す
        if (key.Ch != 0 && !Rune.IsValid(key.Ch)) return core.PassThrough();
        // 結合文字は、未確定の表示に取り込まず、直前の内容を確定してからアプリに通す。
        // U+0300..036F の Latin アクセントのみ ASCII 英字の原文を優先する (濁点・異体字セレクターでは、日本語の表示や選んだ候補をそのまま確定する)
        if (key.Ch != 0 && IsCombining(new Rune(key.Ch))) return core.CommitCombiningForPassThrough(preserveLatinRaw: key.Ch is >= 0x0300 and <= 0x036F);
        // 補助面の文字 (絵文字など) は char に入らないので、未確定の内容を確定してからアプリに通す
        return key.Ch >= 0x10000 ? core.CommitForPassThrough() : null;
    }

    private static bool IsCombining(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
}
