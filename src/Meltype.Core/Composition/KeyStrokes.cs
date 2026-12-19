// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;

namespace Meltype.Composition;

/// <summary>押したキーの文字 (かな配列のかなも)。</summary>
internal static class KeyStrokes
{
    /// <summary>そのキーで入力する文字 (記号・数字を含む)。文字を生まないキーなら null。</summary>
    internal static char? CharOf(KeyPress key) => key.Ch is > '\0' ? key.Ch : null;

    /// <summary>判定中にアプリに通すと入る文字 (<see cref="KeyPress.PassedChar"/>。無ければ入力する文字)。</summary>
    internal static char? PassedChar(KeyPress key) => key.PassedChar ?? key.Ch;
}
