// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.UI;

/// <summary>
/// Meltype の画面の色。設定アプリ (src/Meltype.Settings/MeltypeTheme.cs) と同じロゴの水色。
/// WinForms は OS のダークモードに合わせないので、ライトの色だけを持つ。
/// </summary>
internal static class MeltypeLook
{
    public static readonly Color Sky = Color.FromArgb(0x3A, 0xAE, 0xE8);
    /// <summary>白い地の上の文字に使う濃い水色 (Sky は文字には薄すぎる)。</summary>
    public static readonly Color SkyDeep = Color.FromArgb(0x16, 0x79, 0xB8);
}
