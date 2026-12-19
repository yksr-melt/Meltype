// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Text;
using Meltype.Detection;
using Meltype.Libraries.Chars;

namespace Meltype.Conversion;

/// <summary>
/// 打ったもの (<see cref="State"/>) を読んでいる途中の読み: かな 1 音ずつの単位と、まだ音にならない子音 (k, ky, n …)。
/// <see cref="KeyReader"/> が書き換え、読み終えたら <see cref="TypedText"/> にする。キャッシュ (<see cref="TextReadings"/>) に入れた後は書き換えない。
/// </summary>
internal sealed class TextReading(CompositionTextState state)
{
    public CompositionTextState State { get; } = state;

    public readonly List<CompositionUnit> Units = [];

    public readonly StringBuilder Pending = new();

    /// <summary>確定・変換に進んだ範囲 (<see cref="CompositionTextState.Settled"/>) を読んだ単位の数。この単位は、後ろのキーを読むときも仕上げるときも変えない。</summary>
    public int SettledUnits { get; set; }

    /// <summary>残した音 (<see cref="TypedKey.Kept"/>) までの単位の数。この単位は、後ろに打った英字と合わせて読み直さない。</summary>
    public int KeptUnits { get; set; }

    public DisplayMode Mode => State.Mode;
    public bool KanaInput => State.Options.KanaInput;
    public bool SlashAtStart => State.Options.SlashAtStart;

    public TextReading Clone(CompositionTextState state)
    {
        var copy = new TextReading(state) { SettledUnits = SettledUnits, KeptUnits = KeptUnits };
        copy.Units.AddRange(Units);
        copy.Pending.Append(Pending);
        return copy;
    }
}

/// <summary>
/// 打ったもの (<see cref="TypedKey"/>) を 1 要素ずつ読みに足す処理と、確定・変換に使う読みの仕上げ (数字の後ろの単位・笑いの w)。
/// 作っている途中の読み (<see cref="TextReading"/>) を書き換えるだけで、キャッシュは持たない。
/// </summary>
internal static class KeyReader
{
    /// <summary>打ったもの state をすべて読んで、英数字の間の - を決めた読み (仕上げ <see cref="Finish"/> の前)。</summary>
    public static TextReading Typed(CompositionTextState state, TextEnv env)
    {
        var reading = new TextReading(state);
        foreach (var key in state.Keys) key.ReadInto(reading, env);
        JoinHyphens(reading, env);
        return reading;
    }

    /// <summary>
    /// かな入力の 1 キー。raw はそのキーの英字 (英単語の判定と、英語として見せるときに使う)。
    /// 濁点・半濁点は直前のかなに付ける (か + ゛ → が)。
    /// </summary>
    public static void ReadKana(TextReading state, char raw, char kana)
    {
        if (kana is '゛' or '゜' && state.Units.Count > 0 && state.Units[^1].Kana.Length == 1 &&
            KanaChars.Combine(state.Units[^1].Kana[0], kana) is { } combined)
        {
            var last = state.Units[^1];
            state.Units[^1] = new CompositionUnit(combined.ToString(), last.Raw + raw);
            return;
        }
        state.Units.Add(new CompositionUnit(kana.ToString(), raw.ToString()));
    }

    public static void ReadKept(TextReading state, TextEnv env, char raw, string kana)
    {
        Normalize(state, env, final: true);
        state.Units.Add(new CompositionUnit(kana, raw.ToString()));
        // 残した音は、後ろに打った英字と合わせて読み直さない (残した w の後ろの w を っ にしない)
        state.KeptUnits = state.Units.Count;
    }

    public static void ReadLetter(TextReading state, TextEnv env, char c)
    {
        if (c == '/' && ReadEllipsis(state)) return;
        if (char.IsAsciiLetter(c)) ReadAsciiLetter(state, env, c);
        else ReadSymbolOrDigit(state, env, c);
    }

    /// <summary>/ を続けて打った三点リーダー (…) なら、単位に足して true。</summary>
    private static bool ReadEllipsis(TextReading state)
    {
        // … になった / の続きの / は、同じ … に足す (4〜6 個で ……、7〜9 個で ………: 3 個ごとに … を 1 つ増やす。issue #495)
        if (state.Pending.Length == 0 && state.Units.Count >= 1 && state.Units[^1] is { Kana: [.., '…'] } ellipsis && ellipsis.Raw.Length >= 3 && ellipsis.Raw.All(x => x == '/') &&
            ellipsis.Kana.All(x => x == '…'))
        {
            var raw = ellipsis.Raw + "/";
            state.Units[^1] = new CompositionUnit(new string('…', (raw.Length + 2) / 3), raw);
            return true;
        }
        // / を 3 つ続けて打ったら … (三点リーダー)。URL (file:///) の : の後ろは除く。
        if (state.Pending.Length != 0 || state.Units.Count < 2 || state.Units[^1].Raw != "/" || state.Units[^2].Raw != "/" ||
            state.Units.Count >= 3 && state.Units[^3].Raw == ":") return false;
        state.Units.RemoveRange(state.Units.Count - 2, 2);
        state.Units.Add(new CompositionUnit("…", "///"));
        return true;
    }

    private static void ReadAsciiLetter(TextReading state, TextEnv env, char c)
    {
        // 大文字に続けて打った大文字 (TS, IME の S, M) は略語の 1 文字。後ろのローマ字 (yu) とつなげて かな (しゅ) にしない。
        var lastTyped = state.Pending.Length > 0 ? state.Pending[^1] : state.Units.Count > 0 && state.Units[^1].Raw.Length > 0 ? state.Units[^1].Raw[^1] : '\0';
        if (char.IsAsciiLetterUpper(c) && char.IsAsciiLetterUpper(lastTyped))
        {
            Normalize(state, env, final: true);
            state.Units.Add(new CompositionUnit(c.ToString(), c.ToString()));
            return;
        }
        // 直前の「ローマ字として読めなかった英字」は、次の文字と合わせると読めることがある
        // (test の t を消して u を打つ → s + u = す)。入力途中の子音に戻して読み直す。略語の大文字 (TS の S) は戻さない。
        // 英単語との区切り (commit|suru の t|s) は、単位の途中でも区切りの側 (ReadingLattice.cs) で選ぶ。
        var pulled = new StringBuilder();
        while (state.Units.Count > Math.Max(state.SettledUnits, state.KeptUnits) && state.Units[^1] is { Raw.Length: 1 } last && last.Kana == last.Raw && char.IsAsciiLetter(last.Raw[0]) &&
               !(char.IsAsciiLetterUpper(last.Raw[0]) && state.Units.Count >= 2 && state.Units[^2].Raw is { Length: > 0 } before && char.IsAsciiLetterUpper(before[^1])))
        {
            pulled.Insert(0, last.Raw);
            state.Units.RemoveAt(state.Units.Count - 1);
        }
        state.Pending.Insert(0, pulled.ToString());
        // zh / zj / zk / zl → ← ↓ ↑ →。z が 1 文字のときだけ (puzzle の zz の次の l は英単語)。
        // 大文字の Z は英字 (Zjiku → Z軸。#2704)。
        if (state.Pending.Length == 1 && state.Pending[0] == 'z' && env.Settings.ZSymbols && ZSymbol(c) is { } arrow)
        {
            var raw = state.Pending[0].ToString() + c;
            state.Pending.Clear();
            Normalize(state, env, final: true);
            state.Units.Add(new CompositionUnit(arrow.ToString(), raw));
            return;
        }
        state.Pending.Append(c);
        SplitUnitAfterNumber(state, env, final: false);
        Normalize(state, env, final: false);
    }

    private static void ReadSymbolOrDigit(TextReading state, TextEnv env, char c)
    {
        if (!state.KanaInput && c is ';' or ':' && env.Detector.Romaji.CustomSymbol(c.ToString()) is { } mapped)
        {
            ReadKept(state, env, c, mapped);
            return;
        }
        if (state.Pending.Length > 0 && state.Pending[^1] == 'z' &&
            (env.Detector.Romaji.CustomSymbol("z" + c) ?? (env.Settings.ZSymbols ? ZSymbol(c)?.ToString() : null)) is { } z)
        {
            var raw = state.Pending[^1].ToString() + c;
            state.Pending.Length--;
            Normalize(state, env, final: true);
            state.Units.Add(new CompositionUnit(z, raw));
            return;
        }
        // 記号・数字の前で、途中の n は ん に、読めない子音は英字のまま確定させる。
        Normalize(state, env, final: true);
        // 文章の入力欄で打ち始めに打った / は ・ (Microsoft IME と同じ)。Space で / にできる。
        if (c == '/' && state.Units.Count == 0 && state.SlashAtStart)
        {
            state.Units.Add(new CompositionUnit("・", "/"));
            return;
        }
        // 記号は打った半角のまま読みにし、日本語の中の形は表示・確定するときに決める (NotationRules.Show)。- は JoinHyphens、, . は TypedMarks が決める。
        state.Units.Add(new CompositionUnit(c == '-' ? HyphenKana(state, env, state.Units.Count, joins: false) : c.ToString(), c.ToString()));
    }

    /// <summary>z + 記号: z&gt; → ．、 z/ → ・、z. → …、z, → ‥、z- → ～、z[ → 『、z] → 』。zh zj zk zl → ← ↓ ↑ →。</summary>
    private static char? ZSymbol(char c) => char.ToLowerInvariant(c) switch
    {
        '/' => '・',
        '.' => '…',
        '>' => '．',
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

    /// <summary>
    /// 打った - を、かなの後ろ (入力の始めならキャレットの前のかなの後ろ) だけ長音 (さーばー・らーめん・n-to の ん の後) にし、ほかは半角の - (箇条書き・-v・-10・10-20) にする。
    /// かなの後ろでも、英数字の間で名前・略語をつなぐ - (J-core・e-mail) は半角。打った時点では後ろが分からないので、読みを作った後に決める。
    /// </summary>
    public static void JoinHyphens(TextReading state, TextEnv env)
    {
        for (var i = 0; i < state.Units.Count; i++)
        {
            if (state.Units[i] is not { Raw: "-", Kana: "ー" or "-" } hyphen) continue;
            // すぐ後ろに打ったのが英数字 (かな入力のかなのキーは除く)
            var next = i + 1 < state.Units.Count
                ? state.Units[i + 1] is { Raw: [var c, ..] } unit && (!state.KanaInput || unit.Kana == unit.Raw) ? c : (char?)null
                : state.Pending.Length > 0 ? state.Pending[0] : null;
            var joins = i > 0 && state.Units[i - 1].Raw is [.., var before] && char.IsAsciiLetterOrDigit(before) &&
                next is { } after && char.IsAsciiLetterOrDigit(after) && TypedMarks.JoinsName(state.Units, i, env);
            state.Units[i] = hyphen with { Kana = HyphenKana(state, env, i, joins) };
        }
    }

    // 読みのキャッシュ (TextReadings) は env.Context() を鍵に含むので、キャレットの前の文字が変われば読み直す
    private static string HyphenKana(TextReading state, TextEnv env, int i, bool joins) =>
        !joins && (i == 0 ? env.Context().PrecedingText : state.Units[i - 1].Kana) is [.., var last] && KanaChars.IsKana(last) ? "ー" : "-";

    /// <summary>
    /// 打ったものを読んだだけの単位に、確定・変換に使う読みの仕上げをかける: 数字の後ろの単位を英字のままにし (5min を 5みん にしない)、
    /// 音として確定した入力途中の子音を単位に移し、英字の並びの最後の w の連続 (笑い) を w のまま残す。打ったものは書き換えない。
    /// </summary>
    public static void Finish(TextReading state, TextEnv env)
    {
        SplitUnitAfterNumber(state, env, final: true);
        Normalize(state, env, final: false);
        KeepLaughter(state, env);
    }

    /// <summary>
    /// 英字の並びの最後の w の連続は、チャットの笑い (きたw・だねww・www・ほんと？w)。ww を っw と読まずに、
    /// 1 文字ずつ w のまま残す (確定・変換・記号の直前に呼ぶ)。英単語の最後の w (new・aww) はそのまま。
    /// </summary>
    private static void KeepLaughter(TextReading state, TextEnv env)
    {
        if (state.KanaInput || state.Mode != DisplayMode.Auto) return;
        // 後ろの英字の並びから順に見る (前を入れ替えると後ろの位置がずれるので)
        var end = state.Units.Count;
        var withPending = state.Pending.Length > 0;
        while (end > state.SettledUnits || withPending)
        {
            if (!withPending && !IsLetters(state.Units[end - 1]))
            {
                end--;
                continue;
            }
            var runStart = end;
            while (runStart > state.SettledUnits && IsLetters(state.Units[runStart - 1])) runStart--;
            KeepLaughterAt(state, env, end, withPending);
            withPending = false;
            end = runStart;
        }
    }

    /// <summary>end の手前で終わる英字の並び (withPending なら入力途中の子音も) の最後の w の連続を、笑いなら w の単位にする。笑いの始まりを返す。</summary>
    private static int KeepLaughterAt(TextReading state, TextEnv env, int end, bool withPending)
    {
        var pending = withPending ? state.Pending.ToString() : "";
        if (!pending.All(c => c is 'w' or 'W')) return end;
        var start = end;
        while (start > state.SettledUnits && state.Units[start - 1].Raw is [var c] && c is 'w' or 'W' && state.Units[start - 1].Kana is "っ" or "w" or "W") start--;
        var count = end - start + pending.Length;
        if (count == 0) return end;
        // 1 つだけの w は、日本語のかなの後ろ (きた + w) のときだけ笑いとみなす
        if (count == 1 && !(start > 0 && state.Units[start - 1].Kana is [var kana, ..] && kana is >= 'ぁ' and <= 'ヺ')) return end;
        // 前から続く英単語の終わり (aww・new・show) なら笑いではない。英単語とみなすのは、英字の並びの頭から始まる語か、同梱の辞書の語だけ
        // (english-words.txt の短い語が音の途中から見つかる kiyagat|taw の taw で、笑いの w を英字にしていた)
        var letters = string.Concat(state.Units.Skip(start).Take(end - start).Select(u => u.Raw)) + pending;
        var laugh = letters;
        for (var i = start - 1; i >= 0 && IsLetters(state.Units[i]); i--)
        {
            letters = state.Units[i].Raw + letters;
            var runStart = i == 0 || !IsLetters(state.Units[i - 1]);
            if (letters.Length >= 3 && (runStart ? env.Detector.Words.IsKnownEnglishWord(env.LearnedLanguages, letters) : env.Detector.Words.IsListedEnglishWord(env.LearnedLanguages, letters.ToLowerInvariant()))) return end;
        }
        state.Units.RemoveRange(start, end - start);
        if (withPending) state.Pending.Clear();
        state.Units.InsertRange(start, laugh.Select(w => new CompositionUnit(w.ToString(), w.ToString())));
        return start;
    }

    /// <summary>
    /// 英字を打って、英字かかなを見せている単位か。英字から作った記号 (zl → →) は含めない (英字の並びに入れると、単位・笑いの判定に混ざる)。
    /// </summary>
    private static bool IsLetters(CompositionUnit unit) => unit.Raw.Length > 0 && unit.Raw.All(char.IsAsciiLetter) && unit.Kana.All(char.IsLetter);

    /// <summary>
    /// 数字のすぐ後ろの単位 (10mm、5min、3mol)。ローマ字として読める綴りでも英字のままにする
    /// (10mmで が 10っまで、5min が 5みん、50ccで が 50っcで になっていた: issue #130)。
    /// ローマ字として読めない単位 (kg、cm、px) は今までどおり英字になる。
    /// 数字の後ろでよく打つ日本語 (人 nin、個 ko、回 kai、万 man、度 do、時 ji) と同じ綴りの単位は入れない。
    /// </summary>
    private static readonly ImmutableArray<string> UnitWords =
    [
        "mmol", "kcal", "mhz", "ghz", "khz", "kwh", "mah", "mol", "min", "sec", "rem", "dpi", "ppi", "fps", "bpm", "rpm", "mph", "kph", "ppm", "ppb", "ppt",
        "mm", "cm", "km", "nm", "um", "mg", "kg", "ml", "dl", "ms", "ns", "hz", "kb", "mb", "gb", "tb", "px", "pt", "em", "wh", "cc",
    ];

    /// <summary>
    /// 数字の後ろに打った英字 (と打ちかけ) が単位で始まるなら、その単位を英字のままの単位 (1 文字ずつ) にする。
    /// 単位の後ろにまだ文字が続くとき (10mm + で) か、確定するとき (final) だけ。より長い単位の打ちかけ (mm + o → mmol) なら待つ。
    /// </summary>
    private static void SplitUnitAfterNumber(TextReading state, TextEnv env, bool final)
    {
        // 最後の数字の位置 (その後ろが英字だけのとき)
        var digit = state.Units.Count - 1;
        while (digit >= 0 && IsLetters(state.Units[digit])) digit--;
        // 確定・変換に進んだ範囲の単位は変えない
        if (digit < 0 || digit + 1 < state.SettledUnits || state.Units[digit].Raw is not [var d] || !char.IsAsciiDigit(d)) return;
        var run = string.Concat(state.Units.Skip(digit + 1).Select(u => u.Raw)) + state.Pending;
        var lower = run.ToLowerInvariant();
        // 確定のとき、数字の後ろに母音 1 文字だけ (GPT-4o の 4o) は型番。4お にしない (issue #1417)。
        // 単位 (5min) と同じく、確定するときに決める (打っている間は 4お。続けて打つ 4oku は 4億)。
        // i だけ除くのは、数字の直後の い 1 文字が 位 (1位・2位) として日本語でよく打たれるから。
        // a・u・e・o は、数字の直後で 1 文字だけで終わる日本語の語にならない (を は wo、へ は he と打つ。円 en・億 oku などは
        // 2 文字以上続くので、この決まりに当たらない)
        var digitsStart = digit;
        while (digitsStart > 0 && state.Units[digitsStart - 1].Raw is [var earlier] && char.IsAsciiDigit(earlier)) digitsStart--;
        // 数字のすぐ前がかなとして読んだ英字 (kono|4o の no) なら、日本語の後ろの数字なので、ここでは決めない (前のかなを英字に戻さない)。
        // 数字の前の英字が 1 文字だけ (m3e) なら、英字 1 文字 + 数字 + 英字 1 文字の略語の形 (i18n・m3e) なので、ここでも決めない。
        // かなにならなかった 2 文字以上の英字 (gpt4o) は型番の名前なので対象にする
        var (letters, afterKana) = LettersBefore(state, digitsStart);
        if (final && lower is "a" or "u" or "e" or "o" && letters != 1 && !afterKana)
        {
            state.Units.RemoveRange(digit + 1, state.Units.Count - digit - 1);
            state.Units.Add(new CompositionUnit(run, run));
            state.Pending.Clear();
            return;
        }
        SplitUnitWord(state, env, digit, run, final);
    }

    /// <summary>index より前に続く、英字の単位の英字の数と、その前がかなとして読んだ英字か (かなとして読んだ英字で止める)。</summary>
    private static (int Letters, bool AfterKana) LettersBefore(TextReading state, int index)
    {
        var letters = 0;
        for (var k = index - 1; k >= 0 && state.Units[k].Raw is { Length: > 0 } raw && raw.All(char.IsAsciiLetter); k--)
        {
            if (state.Units[k].Kana != raw) return (letters, true);
            letters += raw.Length;
        }
        return (letters, false);
    }

    /// <summary>数字 (digit の単位) の後ろに打った英字 run が単位 (<see cref="UnitWords"/>) で始まるなら、その単位を英字のままの単位にする。</summary>
    private static void SplitUnitWord(TextReading state, TextEnv env, int digit, string run, bool final)
    {
        var lower = run.ToLowerInvariant();
        foreach (var unit in UnitWords)
        {
            if (!lower.StartsWith(unit, StringComparison.Ordinal)) continue;
            // まだ続きを打つかもしれない。ただし同じ子音を重ねた単位 (cc) は、日本語なら っ + 次の音 で続きが要るので、
            // 打った時点で単位として見せる (50cc を打っている途中に 50っc と出ていた: issue #130)。
            if (lower.Length == unit.Length && !final && !(unit is [var c1, var c2] && c1 == c2 && UnitWords.All(u => u == unit || !u.StartsWith(unit, StringComparison.Ordinal)))) return;
            if (lower.Length > unit.Length && UnitWords.Any(u => u.Length > unit.Length && u.StartsWith(lower[..(unit.Length + 1)], StringComparison.Ordinal))) return;
            // 小文字の母音が続くなら、ローマ字の語の途中 (10mina → 10みな) かもしれないので単位にしない
            // ただし単位の最後の文字の前までがローマ字として読めない (51km|ijou の k) なら、母音とつなげても読めないので単位 (51km以上)
            if (lower.Length > unit.Length && lower[unit.Length] is 'a' or 'i' or 'u' or 'e' or 'o' &&
                env.Detector.Romaji.Analyze(lower[..(unit.Length - 1)]) is { IsValid: true, Partial: "" }) return;
            state.Units.RemoveRange(digit + 1, state.Units.Count - digit - 1);
            foreach (var letter in run[..unit.Length]) state.Units.Add(new CompositionUnit(letter.ToString(), letter.ToString()));
            state.Pending.Clear();
            state.Pending.Append(run[unit.Length..]);
            return;
        }
    }

    /// <summary>Pending のうち、音として確定した部分を単位に移す。</summary>
    private static void Normalize(TextReading state, TextEnv env, bool final)
    {
        if (final) SplitUnitAfterNumber(state, env, final: true);
        var romaji = env.Detector.Romaji;
        while (state.Pending.Length > 0)
        {
            var original = state.Pending.ToString();
            var analysis = romaji.AnalyzeFragment(original.ToLowerInvariant(), final);
            var position = 0;
            foreach (var token in analysis.Tokens)
            {
                state.Units.Add(new CompositionUnit(token.Kana, original.Substring(position, token.Romaji.Length)));
                position += token.Romaji.Length;
            }

            if (analysis.IsValid)
            {
                var rest = original[position..];
                state.Pending.Clear();
                // 確定時: かなにならずに残った子音は英字のまま。
                if (final) foreach (var c in rest) state.Units.Add(new CompositionUnit(c.ToString(), c.ToString()));
                else state.Pending.Append(rest);
                return;
            }

            // ローマ字として読めない文字 (google の l など) は英字 1 文字の単位にして、続きを読み直す。
            state.Units.Add(new CompositionUnit(original[position].ToString(), original[position].ToString()));
            state.Pending.Clear();
            state.Pending.Append(original[(position + 1)..]);
        }
    }
}
