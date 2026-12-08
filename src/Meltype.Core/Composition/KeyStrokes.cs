// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;

namespace Meltype.Composition;

/// <summary>押したキーの文字 (かな配列のかなも) と、キーをアプリに通す処理。</summary>
internal static class KeyStrokes
{
    /// <summary>かな入力で、その打鍵が入力するかなと、そのキーの英字 (英語として見せるとき用)。かなのキーでなければ null。</summary>
    internal static (char Raw, char Kana)? KanaOf(KeyPress key)
    {
        var shift = key.Shift;
        if (Detection.KanaDetector.KanaForKey(key.Position, shift) is not { } kana) return null;
        var raw = CharOf(key) ?? kana;
        // Shift で打った小書き文字 (っ = Shift+Z、ぃ = Shift+E) は、大文字で打った英語 (Z・E) ではない
        // (きのうはたのしかった が たのしかZq になっていた)。
        if (shift && kana != Detection.KanaDetector.KanaForKey(key.Position, false)) raw = char.ToLowerInvariant(raw);
        return (raw, kana);
    }

    /// <summary>そのキーで入力する文字 (記号・数字を含む)。文字を生まないキーなら null。</summary>
    internal static char? CharOf(KeyPress key) => key.Ch is > '\0' ? key.Ch : null;

    /// <summary>判定中にアプリに通すと入る文字 (<see cref="KeyPress.PassedChar"/>。無ければ入力する文字)。</summary>
    internal static char? PassedChar(KeyPress key) => key.PassedChar ?? key.Ch;

    /// <summary>今のキーをアプリに通す。キャレットが動くかもしれないので、直前の語はもう確定し直さない。</summary>
    internal static void PassKey(CompositionState state, CompositionEnv env)
    {
        CompositionLifecycle.ForgetCorrectable(state);
        CompositionOutput.PassCurrent(env);
    }
}
