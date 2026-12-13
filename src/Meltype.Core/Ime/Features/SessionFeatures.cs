// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Ime.Features;

/// <summary><see cref="ImeSession"/> に刺さる機能の一覧。</summary>
internal static class SessionFeatures
{
    /// <summary>
    /// フックを呼ぶ順。
    /// GameChat は FieldModeMemory より前: FieldModeMemory.End が見る入力モードを、ゲームの Enter・Esc で英数に戻した後のものにする。
    /// RecommitCheck は PasteCommits より前: 照合で書き換えた確定の文字で、改行を含むかを見る。
    /// </summary>
    public static readonly IReadOnlyList<ISessionFeature> All =
    [
        new AltKeys(),
        new SnippetInput(),
        new GameChat(),
        new FieldModeMemory(),
        new RecommitCheck(),
        new PasteCommits(),
    ];
}
