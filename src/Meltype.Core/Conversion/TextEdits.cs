// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using Meltype.Detection;
using Meltype.Input;
using Meltype.Libraries.Chars;

namespace Meltype.Conversion;

/// <summary>打ったもの (<see cref="CompositionTextState"/>) を足す・消す・カーソルを動かす操作。どれも操作した後の値を返す。</summary>
internal static class TextEdits
{
    /// <summary>打った文字を、ローマ字入力で打った文字の並びにする (打った英字の一部を読み直す断片)。</summary>
    public static CompositionTextState OfLetters(string raw) => new() { Keys = [.. raw.Select(c => (TypedKey)new TypedKey.Letter(c))] };

    public static CompositionTextState Append(this CompositionTextState state, char c) => state.Add(new TypedKey.Letter(c));

    public static CompositionTextState AppendKana(this CompositionTextState state, char raw, char kana) => state.Add(new TypedKey.Kana(raw, kana));

    /// <summary>キー以外から入った読み (選んだ候補の読みなど) を足す。</summary>
    public static CompositionTextState AppendReading(this CompositionTextState state, string kana) => kana.Aggregate(state, (s, c) => s.Add(new TypedKey.Reading(c)));

    /// <summary>かな配列の打鍵。単打は JIS かな同様、英語と判定できるようにする。シフトとの組み合わせは表示だけに使う。</summary>
    public static CompositionTextState AppendLayoutKana(this CompositionTextState state, string kana, string keys, bool repeat)
    {
        if (kana is [var sound] && keys is [var key])
        {
            if (!repeat) return state.AppendKana(key, sound);
            // 長押しで増えたかなは、最初の打鍵も含めて英単語にはしない (W の長押し → かかか)。
            var last = (state.Caret ?? state.Keys.Count) - 1;
            if (last >= 0 && state.Keys[last] is TypedKey.Kana previous && previous.Key == key && previous.Value == sound)
                state = state with { Keys = state.Keys.SetItem(last, new TypedKey.Reading(sound, keys)) };
        }
        for (var i = 0; i < kana.Length; i++)
            state = state.Add(new TypedKey.Reading(kana[i], i == 0 ? keys : ""));
        return state;
    }

    private static CompositionTextState Add(this CompositionTextState state, TypedKey key) =>
        state.Caret is null ? state with { Keys = state.Keys.Add(key) } : state.WithBeforeCaret(state.BeforeCaret().Add(key));

    /// <summary>読みの途中を直していたら、カーソルを外す (末尾にする)。打ちかけのローマ字は、後ろの読みの単位の前で確定させる (<see cref="TypedKey.Kept"/>)。</summary>
    public static CompositionTextState MergeTail(this CompositionTextState state) => state.Caret is null ? state : state with { Caret = null };

    /// <summary>
    /// 読みの途中を直すカーソルを動かす (← → Home End)。打ちかけのローマ字があれば動かさない。動かしたら、動かした後の値。
    /// ← と Home は、カーソルより前を見えている読みの単位どおりの打った要素にする (確定・変換に進んだ範囲で直した読みも、見えていたまま)。
    /// </summary>
    public static CompositionTextState? MoveCaret(this CompositionTextState state, TextEnv env, int vk)
    {
        var reading = TypedText.Of(state, env);
        if (reading.Pending.Length > 0) return null;
        var tail = state.Keys.Skip(state.Caret ?? state.Keys.Count);
        switch (vk)
        {
            case VirtualKeys.Left when reading.Units.Count > 0:
                var before = UnitKeys(reading.Units.SkipLast(1)).ToList();
                return state with { Keys = [.. before, .. UnitKeys([reading.Units[^1]]), .. tail], Caret = before.Count, Settled = null };
            case VirtualKeys.Right when state.HasTail:
                return state with { Caret = state.Caret + FirstUnitKeys(state) };
            case VirtualKeys.Home:
                return state with { Keys = [.. UnitKeys(reading.Units), .. tail], Caret = 0, Settled = null };
            case VirtualKeys.End:
                return state.MergeTail();
            default:
                return null;
        }
    }

    /// <summary>カーソルのすぐ後ろの単位を消す (Delete)。</summary>
    public static CompositionTextState RemoveNext(this CompositionTextState state) => state with { Keys = state.Keys.RemoveRange(state.Caret!.Value, FirstUnitKeys(state)) };

    // カーソルのすぐ後ろの単位の要素の数 (Kept と、続く KeptRaw)
    private static int FirstUnitKeys(CompositionTextState state)
    {
        var start = state.Caret!.Value;
        var end = start + 1;
        while (end < state.Keys.Count && state.Keys[end] is TypedKey.KeptRaw) end++;
        return end - start;
    }

    /// <summary>単位どおりに読む打った要素 (<see cref="TypedKey.Kept"/>・<see cref="TypedKey.KeptRaw"/>)。</summary>
    private static IEnumerable<TypedKey> UnitKeys(IEnumerable<CompositionUnit> units) =>
        units.SelectMany(u => u.Raw.Select((c, i) => i == 0 ? (TypedKey)new TypedKey.Kept(c, u.Kana) : new TypedKey.KeptRaw(c)));

    /// <summary>カーソルより前だけの値 (打つ・消す・読むのはここ)。読みの途中を直していなければそのまま。</summary>
    public static CompositionTextState BeforeCaret(this CompositionTextState state) =>
        state.Caret is { } caret ? state with { Keys = state.Keys.GetRange(0, caret), Caret = null } : state;

    /// <summary>カーソルより前を before にした値。</summary>
    private static CompositionTextState WithBeforeCaret(this CompositionTextState state, CompositionTextState before) =>
        before with { Keys = before.Keys.AddRange(state.Keys.Skip(state.Caret!.Value)), Caret = before.Keys.Count };

    /// <summary>確定・変換に進んだ: 今までに打った範囲を、今の表示の形で読んだ形に決める (<see cref="CompositionTextState.Settled"/>)。</summary>
    public static CompositionTextState Settle(this CompositionTextState state) =>
        state.Settled is { } settled && settled.Count == state.Keys.Count && settled.Mode == state.Mode ? state : state with { Settled = new Settlement(state.Keys.Count, state.Mode, state.Settled) };

    /// <summary>
    /// 自動判定の表示で確定するときの値 (F6〜F10 で表示の形を選ぶ前に見えていた形)。確定・変換に進んだ範囲も、自動判定の表示で読む。
    /// </summary>
    public static CompositionTextState Automatic(this CompositionTextState state) =>
        (state with { Mode = DisplayMode.Auto, Settled = AutomaticSettlement(state.Settled) }).Settle();

    private static Settlement? AutomaticSettlement(Settlement? settled) =>
        settled is null ? null : settled with { Mode = DisplayMode.Auto, Previous = AutomaticSettlement(settled.Previous) };

    /// <summary>確定・変換に進んだ範囲を決めていない値。</summary>
    public static CompositionTextState Unsettled(this CompositionTextState state) => state.Settled is null ? state : state with { Settled = null };

    /// <summary>
    /// 打ったものを読んだ単位 (<see cref="TypedText.TypedOf"/>) の [start, end) を打った要素を、正しい読み (カタカナ) に置き換える。end が単位の数を超えるときは入力途中の子音も含む。
    /// かなの読みにする (英字の Raw を持たないので、英語と判定されることはない)。
    /// 単位は、確定・変換に進んだ範囲を決めずに読んだもの (<see cref="Unsettled"/>: 単位の位置が打った要素と揃う)。置き換えたら範囲も決め直す。
    /// </summary>
    public static CompositionTextState ReplaceReading(this CompositionTextState state, TextEnv env, int start, int end, string rightKatakana)
    {
        state = state.Unsettled();
        var typed = TypedText.TypedOf(state, env);
        var from = typed.Units.Take(start).Sum(u => u.Raw.Length);
        var to = end > typed.Units.Count ? state.Keys.Count : typed.Units.Take(end).Sum(u => u.Raw.Length);
        var reading = KanaChars.ToHiragana(rightKatakana).Select(c => (TypedKey)new TypedKey.Reading(c));
        return state with { Keys = state.Keys.RemoveRange(from, to - from).InsertRange(from, reading) };
    }

    /// <summary>1 音 (または 1 文字) 消す。入力途中の子音があればそれを 1 文字消す。残った打ったものは読み直す。</summary>
    public static CompositionTextState RemoveLast(this CompositionTextState state, TextEnv env) => state.Caret is null
        ? RemoveLast(state, env, materialized: false)
        : state.WithBeforeCaret(RemoveLast(state.BeforeCaret(), env, materialized: false));

    /// <param name="materialized">確定・変換に進んだ範囲が <see cref="Materialized"/> の形 (範囲の単位と打った要素の位置が揃う)。</param>
    private static CompositionTextState RemoveLast(CompositionTextState state, TextEnv env, bool materialized)
    {
        var typed = TypedText.TypedOf(state, env);
        var count = RemovedKeys(typed, out var kept);
        // 確定・変換に進んだ範囲の中まで消すなら、範囲の読んだ単位を打った要素にしてから消す (範囲を縮める)
        if (!materialized && state.Settled is { } settled && (count > state.Keys.Count - settled.Count || kept < typed.SettledUnits))
            return RemoveLast(Materialized(state, settled, env, rereadLast: kept is null), env, materialized: true);
        var keys = state.Keys.RemoveRange(state.Keys.Count - count, count);
        if (keys.IsEmpty) return state with { Keys = keys, Settled = null, Mode = DisplayMode.Auto, Case = LetterCase.AsTyped, SuggestionAccepted = false };
        var shortened = state.Settled is { } range && range.Count > keys.Count ? range with { Count = keys.Count } : state.Settled;
        // 範囲が入力途中の子音で終わっていれば (-nihon の Tab の n)、範囲の後ろの単位はその子音の打った要素から始まる (続けて打った , と読んだ ん)
        var settledEnd = state.Settled is { } settledRange ? settledRange.Count - TextReadings.SettledReading(state, settledRange, env).Pending.Length : 0;
        return KeepUnits(state with { Keys = keys, Settled = shortened }, env, typed.Units.Take(kept ?? 0).ToList(), typed.SettledUnits, settledEnd);
    }

    /// <summary>
    /// 確定・変換に進んだ範囲 settled を、その範囲を読んだ単位どおりの打った要素 (<see cref="TypedKey.Kept"/>・<see cref="TypedKey.KeptRaw"/>) にした値。
    /// 範囲の単位 (笑いの w・数字の後ろの単位) は、範囲を決めずに読み直すと変わるので、範囲の中を消す前にこの形にする。
    /// rereadLast なら、最後の単位は打った英字のまま入力途中の子音と一緒に読み直す (入力途中の子音を消すと、後ろのキーを見て決めた ww の っ も決め直す)。
    /// </summary>
    private static CompositionTextState Materialized(CompositionTextState state, Settlement settled, TextEnv env, bool rereadLast)
    {
        var reading = TextReadings.SettledReading(state, settled, env);
        var frozen = rereadLast && reading.Units.Count > 0 && reading.Units[^1].Raw.All(char.IsAsciiLetter) ? reading.Units.Count - 1 : reading.Units.Count;
        var units = UnitKeys(reading.Units.Take(frozen));
        var reread = string.Concat(reading.Units.Skip(frozen).Select(u => u.Raw)) + reading.Pending;
        var prefix = units.Concat(reread.Select(c => (TypedKey)new TypedKey.Letter(c))).ToImmutableList();
        return state with { Keys = prefix.AddRange(state.Keys.Skip(settled.Count)), Settled = new Settlement(prefix.Count, settled.Mode, null) };
    }

    /// <summary>
    /// 消した後に残した単位 kept を、見えていたときの音のまま残す。読み直して変わる 1 文字のかなの単位 (後ろのキーを見て決めた っ・ん) を <see cref="TypedKey.Kept"/> にする。
    /// 英字のままの単位 (abc の b) は、読み直して入力途中の子音になっても同じ文字に見えるので残さない。
    /// </summary>
    /// <param name="settledEnd">確定・変換に進んだ範囲の後ろの単位が始まる、打った要素の位置。</param>
    private static CompositionTextState KeepUnits(CompositionTextState state, TextEnv env, List<CompositionUnit> kept, int settledUnits, int settledEnd)
    {
        for (var i = settledUnits; i < kept.Count;)
        {
            var units = TypedText.TypedOf(state, env).Units;
            if (i < units.Count && units[i] == kept[i])
            {
                i++;
                continue;
            }
            // 確定・変換に進んだ範囲の後ろの単位は、打った要素と位置が揃う
            var offset = settledEnd + kept.Skip(settledUnits).Take(i - settledUnits).Sum(u => u.Raw.Length);
            if (kept[i].Raw.Length != 1 || kept[i].Kana == kept[i].Raw || state.Keys[offset] is TypedKey.Kept)
            {
                i++;
                continue;
            }
            state = state with { Keys = state.Keys.SetItem(offset, new TypedKey.Kept(kept[i].Raw[0], kept[i].Kana)) };
        }
        return state;
    }

    /// <summary>BackSpace で消す、打ったものの要素の数 (打った文字の数)。kept は、消した後に残す単位の数。null なら残った打ったものを読み直す (入力途中の子音・保護範囲の 1 文字を消す)。</summary>
    private static int RemovedKeys(TypedText text, out int? kept)
    {
        kept = null;
        // 保護範囲 (メンション・URL・パス) の中は、1 音 (く・ら…) ではなく打った原文の 1 文字ずつ消す。
        if (!text.KanaInput && (text.HasProtectedTail() || text.Pending.Length == 0 && text.Units.Count > 0 &&
            text.ProtectedSpans().Any(span => span.End > text.Raw.Length - text.Units[^1].Raw.Length)))
            return 1;
        // 打ちかけの子音を 1 文字消す。後ろのキーを見て決めた単位 (ff の っ、nk の ん) は、残った原文を読み直すので決め直す
        // (ff + BackSpace + uronto が っうろんと、nk + BackSpace + a が んあ になっていた: issue #1636)
        if (text.Pending.Length > 0) return 1;
        if (text.Units.Count == 0) return 0;
        // 見えている最後の 1 音 (英字なら 1 文字) の分。単位 (nn|o・sha) とラティスの区切り (python|no・medals|ha) は揃うとは限らない。
        var length = text.KanaInput ? text.Units[^1].Raw.Length : TailLength(text);
        // 消す音を含む単位より前の単位は残す (子音の後ろまで打った っ: matcha + BackSpace は まっ)
        var left = text.Units.Count;
        for (var removed = 0; left > 0 && removed < length; left--) removed += text.Units[left - 1].Raw.Length;
        kept = left;
        return length;
    }

    /// <summary>Backspace で消す原文の長さ (英字なら 1 文字、日本語の区間なら区間を読み直した最後の 1 音)。</summary>
    private static int TailLength(TypedText text)
    {
        if (text.Mode is DisplayMode.HalfWidthAlphanumeric or DisplayMode.FullWidthAlphanumeric) return 1;
        var segment = text.Mode == DisplayMode.Auto && text.Segments() is { Count: > 0 } segments ? segments[^1] : default;
        if (segment.IsEnglish) return 1;
        var fragment = TypedText.Fragment(segment.Raw ?? "", text.Env);
        return fragment.Pending.Length == 0 && fragment.Units.Count > 0 ? fragment.Units[^1].Raw.Length : text.Units[^1].Raw.Length;
    }

    /// <summary>打った文字の保護区間。</summary>
    public static IReadOnlyList<ProtectedSpan> ProtectedSpans(this CompositionTextState state) =>
        TextSegments.ProtectedSpans(state.Options.KanaInput, state.TypedRaw, state.Options.SlashAtStart && state.Keys is [TypedKey.Letter { Char: '/' }, ..], state.Options.EnglishMentions);

    /// <summary>打った文字の末尾が保護区間で終わっているか。</summary>
    public static bool HasProtectedTail(this CompositionTextState state) => state.ProtectedSpans() is [.., var last] && last.End == state.TypedRaw.Length;
}
