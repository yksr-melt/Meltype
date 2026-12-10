// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Notation;

namespace Meltype.Conversion;

/// <summary>入力途中の子音の読みと、z + 記号の文字。</summary>
internal static partial class CompositionText
{
    private static string PendingText(TextReading state, TextEnv env, bool final)
    {
        var pending = CompositionText.Pending(state);
        if (pending.Length == 0) return "";
        return env.Detector.Romaji.ConvertLenient(pending.ToLowerInvariant(), final);
    }

    /// <summary>
    /// 打った英字の [start, end) に入っている、入力途中の子音の読み。
    /// 区間分けは入力途中の子音の途中でも区切る (bug|w の g は英語の区間、w は日本語の区間) ので、区間には入力途中の子音の一部だけが入ることがある (#2417)。
    /// </summary>
    private static string PendingText(TextReading state, TextEnv env, int start, int end, bool final)
    {
        var pending = CompositionText.Pending(state);
        var unitsEnd = CompositionText.Raw(state).Length - pending.Length;
        var inRange = pending[Math.Clamp(start - unitsEnd, 0, pending.Length)..Math.Clamp(end - unitsEnd, 0, pending.Length)];
        return inRange.Length == 0 ? "" : env.Detector.Romaji.ConvertLenient(inRange.ToLowerInvariant(), final);
    }

    /// <summary>最後の区間 last に入っている、入力途中の子音の読み。</summary>
    private static string PendingText(TextReading state, TextEnv env, CompositionSegment last, bool final)
    {
        var length = CompositionText.Raw(state).Length;
        return CompositionText.PendingText(state, env, length - last.Raw.Length, length, final);
    }

    /// <summary>z + 記号 (Microsoft IME と同じ): z/ → ・、z. → …、z, → ‥、z- → ～、z[ → 『、z] → 』。zh zj zk zl → ← ↓ ↑ →。</summary>
    private static char? ZSymbol(char c) => char.ToLowerInvariant(c) switch
    {
        '/' => '・',
        '.' => '…',
        ',' => '‥',
        '-' => '～',
        '[' => '『',
        ']' => '』',
        'h' => '←',
        'j' => '↓',
        'k' => '↑',
        'l' => '→',
        _ => null,
    };
}
