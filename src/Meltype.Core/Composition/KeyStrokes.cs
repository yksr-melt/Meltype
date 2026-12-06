// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;

namespace Meltype.Composition;

/// <summary>押したキーの文字 (かな配列のかなも) と、キーをアプリに通す処理。</summary>
internal static class KeyStrokes
{
    /// <summary>かな入力で、その打鍵が入力するかなと、そのキーの英字 (英語として見せるとき用)。かなのキーでなければ null。</summary>
    internal static (char Raw, char Kana)? KanaOf(CompositionState state, KeyEvent e, int position)
    {
        var shift = state.Shift;
        if (Detection.KanaDetector.KanaForKey(position, shift) is not { } kana) return null;
        var raw = CharOf(e) ?? kana;
        // Shift で打った小書き文字 (っ = Shift+Z、ぃ = Shift+E) は、大文字で打った英語 (Z・E) ではない
        // (きのうはたのしかった が たのしかZq になっていた)。
        if (shift && kana != Detection.KanaDetector.KanaForKey(position, false)) raw = char.ToLowerInvariant(raw);
        return (raw, kana);
    }

    /// <summary>そのキーで入力する文字 (記号・数字を含む)。文字を生まないキーなら null。</summary>
    internal static char? CharOf(KeyEvent e) => e.Scan is > 0 and < 0x10000 ? (char)e.Scan : null;

    /// <summary>今のキーをアプリに通す。キャレットが動くかもしれないので、直前の語はもう確定し直さない。</summary>
    internal static void PassKey(CompositionState state, CompositionEnv env)
    {
        CompositionLifecycle.ForgetCorrectable(state);
        CompositionOutput.PassCurrent(env);
    }
}
