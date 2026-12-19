// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using System.Collections.Immutable;
using Meltype.Libraries.Chars;
using Meltype.Libraries.Lexicon;

namespace Meltype.Input;

/// <summary>かな入力の配列 (issue #1415)。</summary>
public enum KanaLayout
{
    /// <summary>JIS かな配列 (キーボードの刻印どおり)。</summary>
    [System.ComponentModel.Description("JIS かな")] Jis,
    /// <summary>月配列 (U9。D・K の前置シフト)。</summary>
    [System.ComponentModel.Description("月配列 (U9)")] Tsuki,
    /// <summary>花配列 (D・K の前置シフト)。</summary>
    [System.ComponentModel.Description("花配列")] Hana,
    /// <summary>NICOLA (親指シフト。無変換・変換が左右の親指キー)。</summary>
    [System.ComponentModel.Description("NICOLA (親指シフト)")] Nicola,
    /// <summary>中指 NICOLA (NICOLA に加え、K + 左手のキーで左シフト、D + 右手のキーで右シフト)。</summary>
    [System.ComponentModel.Description("中指NICOLA")] NakayubiNicola,
    /// <summary>TRON 配列 (親指シフト。無変換・変換が左右の親指キー)。</summary>
    [System.ComponentModel.Description("TRON 配列")] Tron,
    // 数値で書いた config.json の番号がずれないように、月配列 (U9) の隣でなく最後に置く
    /// <summary>月配列 2-263 式 (D・K の前置シフト)。</summary>
    [System.ComponentModel.Description("月配列 (2-263)")] Tsuki2263,
}

/// <summary>ローマ字入力のキーの配列 (issue #1415)。</summary>
public enum RomajiLayout
{
    [System.ComponentModel.Description("QWERTY")] Qwerty,
    /// <summary>SKY 配列 (白鳥・小橋 1987 の基本配列。左手が子音、右手が母音・二重母音・撥音)。</summary>
    [System.ComponentModel.Description("SKY 配列")] Sky,
}

/// <summary>SKY 配列: QWERTY の位置のキーを、ローマ字の綴りにする (issue #1415)。</summary>
internal static class SkyLayout
{
    // 二重母音・撥音のキーは、そのまま読めるローマ字にする (ん は nn。un + a が う + な にならないように)
    private static readonly FrozenDictionary<int, string> Keys = new Dictionary<int, string>()
    {
        [0x51] = ",", [0x57] = "w", [0x45] = "r", [0x52] = "m", [0x54] = "h",
        [0x59] = "uu", [0x55] = "ai", [0x49] = "ou", [0x4F] = ".", [0x50] = "ei",
        [0x41] = "n", [0x53] = "t", [0x44] = "s", [0x46] = "k", [0x47] = "y",
        [0x48] = "u", [0x4A] = "a", [0x4B] = "o", [0x4C] = "i", [0xBB] = "e",
        [0x5A] = "p", [0x58] = "d", [0x43] = "z", [0x56] = "g", [0x42] = "b",
        [0x4E] = "unn", [0x4D] = "ann", [0xBC] = "onn", [0xBE] = "inn", [0xBF] = "enn",
    }.ToFrozenDictionary();

    /// <summary>そのキーのローマ字。SKY 配列のキーでなければ null。</summary>
    public static string? Romaji(int vk) => Keys.GetValueOrDefault(vk);
}

/// <summary>かな配列の 1 打鍵の結果。</summary>
/// <param name="Handled">配列のキーとして扱った (false ならふつうのキーとして処理する)。</param>
/// <param name="RemoveLast">先に入力中の文字から消す音の数 (後から押した親指キー・中指キーで、前の文字を打ち直すとき)。</param>
/// <param name="Kana">入力するかな (空なら何も足さない。前置シフトのキーなど)。</param>
internal readonly record struct KanaStroke(bool Handled, int RemoveLast = 0, string Kana = "", string Keys = "", bool Repeat = false)
{
    public static KanaStroke NotHandled => default;
    public static KanaStroke Consumed => new(true);
}

/// <summary>キーを離した結果。</summary>
/// <param name="ThumbTap">親指キーを文字に使わずに離した (親指キーのもとの働き: 変換・無変換をする)。</param>
/// <param name="Stroke">離したことで決まった打ち直し (中指NICOLA: シフトのキーを押したまま離した文字キーを、シフト面で打ち直す)。</param>
internal readonly record struct KanaKeyUp(bool ThumbTap, KanaStroke Stroke);

/// <summary>
/// かな配列 (JIS かなも) で、打鍵をかなにする (issue #1415)。キーをかなに読むのはこのクラスだけ。表は dictionaries/tables/kana-layouts.txt (配列ごとの「打つキー → かな」)。
/// 打つキーの書き方で、読み方が 2 つある。
/// <list type="bullet">
/// <item>並び (d f): 前置シフト。打ったキーの並びが表の並びの途中なら、次のキーを待つ。</item>
/// <item>同時 (L+f): 押したままのキーと合わせて読む。押したままの親指キー (L・R) とはいつでも、
/// ほかのキーとは、押してから <see cref="ChordWindowMs"/> 以内に次のキーを押したとき。押したときはシフトなしの文字にしておき、
/// 組み合わせになったら打ち直す (文字キーの直後に押した親指キーも同時打鍵)。</item>
/// </list>
/// 中指NICOLA の D・K のシフトだけは、時間でなく離した順で決める: 文字キーを D・K より先に離したときだけシフトにする
/// (D・K を先に離したら、速く打って重なっただけ: て と は てと のまま)。
/// </summary>
internal sealed record KanaLayoutEngine(KanaLayout Layout)
{
    /// <summary>同時打鍵とみなす時間 (ミリ秒)。</summary>
    public const int ChordWindowMs = 100;

    public const int LeftThumb = 0x1D, RightThumb = 0x1C;

    private static readonly Lazy<FrozenDictionary<KanaLayout, Table>> Tables = new(() => Table.Load(DictionarySource.ReadEmbedded("kana-layouts.txt")));

    /// <summary>
    /// 1 つの配列の表。並びは「仮想キーを , でつないだもの」、同時は「押したままのキー (小さい順に +) → 文字キー」、Shifted は Shift を押しながら打つキー → かな。
    /// </summary>
    private sealed record Table(FrozenDictionary<string, string> Sequences, FrozenSet<string> Prefixes, FrozenDictionary<(string Shifts, int Key), string> Chords,
        FrozenDictionary<int, string> Shifted)
    {
        public static FrozenDictionary<KanaLayout, Table> Load(string text)
        {
            var tables = new Dictionary<KanaLayout, (Dictionary<string, string> Sequences, HashSet<string> Prefixes, Dictionary<(string Shifts, int Key), string> Chords, Dictionary<int, string> Shifted)>();
            foreach (var line in text.Split('\n'))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                var cells = line.TrimEnd('\r').Split('\t');
                var layout = Enum.Parse<KanaLayout>(cells[0]);
                if (!tables.TryGetValue(layout, out var table)) tables[layout] = table = (new(StringComparer.Ordinal), new(StringComparer.Ordinal), [], []);
                if (cells[1].StartsWith("S+", StringComparison.Ordinal))
                {
                    table.Shifted[KeyOf(cells[1][2..])] = cells[2];
                    continue;
                }
                if (cells[1].Contains('+'))
                {
                    var keys = cells[1].Split('+').Select(KeyOf).ToArray();
                    table.Chords[(Id(keys[..^1]), keys[^1])] = cells[2];
                    continue;
                }
                var sequence = string.Join(',', cells[1].Split(' ').Select(KeyOf));
                table.Sequences[sequence] = cells[2];
                for (var end = sequence.IndexOf(','); end > 0; end = sequence.IndexOf(',', end + 1)) table.Prefixes.Add(sequence[..end]);
            }
            return tables.ToFrozenDictionary(e => e.Key, e => new Table(
                e.Value.Sequences.ToFrozenDictionary(StringComparer.Ordinal), e.Value.Prefixes.ToFrozenSet(StringComparer.Ordinal), e.Value.Chords.ToFrozenDictionary(),
                e.Value.Shifted.ToFrozenDictionary()));
        }

        private static int KeyOf(string name) => name switch
        {
            "L" => LeftThumb,
            "R" => RightThumb,
            _ when name.Length == 1 && JisKeys.Names.IndexOf(name[0], StringComparison.Ordinal) is >= 0 and var index => JisKeys.Vks[index],
            _ => throw new FormatException($"kana-layouts.txt: 知らないキー {name}"),
        };
    }

    private static string Id(IEnumerable<int> keys) => string.Join('+', keys.Order());

    private Table KanaTable => Tables.Value[Layout];

    /// <summary>
    /// 押しているキー (同じキーは 1 つ)。Emitted はそのキーで入れて、まだ打ち直していない文字の数。Shifting は組み合わせのシフトに使った (押している間は連続シフト)。
    /// Target は組み合わせの文字キーにした (シフトには使わない)。OnRelease は中指NICOLA で、D・K より先に離したら打ち直すかなと、そのシフトのキーと、消す音の数。
    /// </summary>
    private sealed record Held(int Vk, long Time, int Emitted, bool Shifting = false, bool Target = false, (string Kana, Press Shift, int RemoveLast)? OnRelease = null)
    {
        public Press Press => new(Vk, Time);
    }

    /// <summary>押したキーを、仮想キーと押した (リピートした) 時刻で見分ける。離して押し直したキーを、前に押したものと取り違えない。</summary>
    private readonly record struct Press(int Vk, long Time);

    private ImmutableList<Held> HeldKeys { get; init; } = [];

    // 直前に文字を入れたキー。中指の打ち直しで、シフトキー自身の文字も消せるのは、その文字が直前の出力のときだけ。
    private Press? LastOutput { get; init; }

    // 前置シフトの並びの打ちかけ (仮想キーを , でつないだもの)
    private string Sequence { get; init; } = "";

    /// <summary>親指キーを押したままか (離すまで、離したことを受け取る必要がある)。</summary>
    public bool ThumbHeld => HeldKeys.Any(key => IsThumb(key.Vk));

    /// <summary>前置シフトのキーを押して、次のキーを待っているか。</summary>
    public bool HasPrefix => Sequence.Length > 0;

    /// <summary>今も押しているキー press。</summary>
    private Held? Find(Press press) => HeldKeys.Find(key => key.Press == press);

    /// <summary>押しているキー vk を update で変えた状態。</summary>
    private KanaLayoutEngine WithHeld(int vk, Func<Held, Held> update) => this with { HeldKeys = HeldKeys.ConvertAll(key => key.Vk == vk ? update(key) : key) };

    /// <summary>押しているキーの、中指NICOLA の打ち直しを忘れた状態 (次の文字が入ったら、前の打ち直しはもう末尾ではない。古い削除数で別の文字を消さない)。</summary>
    private KanaLayoutEngine WithoutOnRelease() => this with { HeldKeys = HeldKeys.ConvertAll(key => key with { OnRelease = null }) };

    private static bool IsThumb(int vk) => vk is LeftThumb or RightThumb;

    private static string KeyLabel(int vk) => vk switch
    {
        LeftThumb => "［左親指］",
        RightThumb => "［右親指］",
        _ => JisKeys.Vks.IndexOf(vk) is >= 0 and var index ? char.ToLowerInvariant(JisKeys.Names[index]).ToString() : "",
    };

    /// <summary>打ちかけ (前置シフト・同時打鍵の打ち直し) を忘れた状態。入力を確定・取り消したときに使う。押したままの親指キーは離すまで覚えておく。</summary>
    public KanaLayoutEngine WithoutPending() => this with { Sequence = "", LastOutput = null, HeldKeys = HeldKeys.RemoveAll(key => !IsThumb(key.Vk)) };

    /// <summary>キーを押した。shift は Shift キー (小指シフト) を押しているか。Shift を押したキーは、表の S+ のかな (無ければふつうの英字・記号)。</summary>
    public (KanaLayoutEngine Next, KanaStroke Stroke) Down(int vk, bool shift, long time)
    {
        var table = KanaTable;
        if (shift) return (this, table.Shifted.TryGetValue(vk, out var shifted) ? new KanaStroke(true, 0, shifted, ShiftedLabel(table, vk, shifted)) : KanaStroke.NotHandled);
        // 表の段のキーと親指キーのほか (BackSpace・Enter・Esc・Space など) は、ふつうのキー
        if (JisKeys.Vks.IndexOf(vk) < 0 && !IsThumb(vk)) return (this, KanaStroke.NotHandled);
        if (HeldKeys.Find(key => key.Vk == vk) is { } repeated)
        {
            // シフト自身のリピートは止める。文字の長押しは押したままの親指の面で繰り返す。
            if (IsThumb(vk) || repeated.Shifting || Layout == KanaLayout.NakayubiNicola && vk is 0x44 or 0x4B) return (this, KanaStroke.Consumed);
            var thumb = HeldKeys.Find(key => IsThumb(key.Vk));
            var kana = thumb is not null ? table.Chords.GetValueOrDefault(($"{thumb.Vk}", vk)) : table.Sequences.GetValueOrDefault($"{vk}");
            var next = WithoutOnRelease().WithHeld(vk, key => key with { Time = time, Emitted = kana?.Length ?? 0, Target = thumb is not null }) with { LastOutput = new Press(vk, time) };
            return (next, kana is null ? KanaStroke.Consumed : new KanaStroke(true, 0, kana, (thumb is null ? "" : KeyLabel(thumb.Vk)) + KeyLabel(vk), Repeat: true));
        }
        return table.Chords.Count > 0 ? Chord(table, vk, time) : Sequenced(table, vk);
    }

    /// <summary>
    /// Shift で打ったキーの表記。Shift で別のかなになるキー (っ = Shift+Z) は小文字、同じかなのキーは大文字 (英語として見せるとき、大文字で打った英字にする)。
    /// 小書き文字を大文字にすると、きのうはたのしかった が たのしかZq になる。
    /// </summary>
    private static string ShiftedLabel(Table table, int vk, string kana) =>
        table.Sequences.GetValueOrDefault($"{vk}") == kana ? KeyLabel(vk).ToUpperInvariant() : KeyLabel(vk);

    private (KanaLayoutEngine, KanaStroke) Sequenced(Table table, int vk)
    {
        var sequence = Sequence.Length == 0 ? $"{vk}" : $"{Sequence},{vk}";
        if (table.Prefixes.Contains(sequence)) return (this with { Sequence = sequence }, KanaStroke.Consumed);
        var next = this with { Sequence = "" };
        if (table.Sequences.TryGetValue(sequence, out var kana))
            return (next, new KanaStroke(true, 0, kana, string.Concat(sequence.Split(',').Select(key => KeyLabel(int.Parse(key, System.Globalization.CultureInfo.InvariantCulture))))));
        // 前置シフトの次の、表に無いキーは何も入れない。前置シフトでもないキーはふつうのキー
        return (next, sequence.Contains(',') ? KanaStroke.Consumed : KanaStroke.NotHandled);
    }

    private (KanaLayoutEngine, KanaStroke) Chord(Table table, int vk, long time)
    {
        if (IsThumb(vk))
        {
            // 左右が重なっても、最後に押した親指の面を使う。交代した親指の解放は単独タップにしない。
            var next = this with { HeldKeys = HeldKeys.RemoveAll(key => IsThumb(key.Vk)) };
            // 文字キーの直後 (押したまま ChordWindowMs 以内) の親指キー: その文字を打ち直す
            if (LastOutput is { } output && next.Find(output) is { Target: false, Shifting: false, Emitted: > 0 } last && time - last.Time <= ChordWindowMs &&
                table.Chords.TryGetValue(($"{vk}", last.Vk), out var shifted))
            {
                next = next.WithHeld(last.Vk, key => key with { Emitted = shifted.Length, Target = true });
                return (next with { HeldKeys = next.HeldKeys.Add(new Held(vk, time, 0, Shifting: true)) }, new KanaStroke(true, last.Emitted, shifted, KeyLabel(last.Vk) + KeyLabel(vk)));
            }
            next = next with { HeldKeys = next.HeldKeys.Add(new Held(vk, time, 0)) };
            return (next, table.Chords.Keys.Any(chord => chord.Shifts == $"{vk}") ? KanaStroke.Consumed : KanaStroke.NotHandled);
        }
        // 押したままの親指キー: その面の文字 (無ければ何も入れない)
        if (HeldKeys.Find(key => IsThumb(key.Vk)) is { } held)
        {
            var thumbKana = table.Chords.GetValueOrDefault(($"{held.Vk}", vk));
            var next = WithHeld(held.Vk, key => key with { Shifting = true });
            next = next with { HeldKeys = next.HeldKeys.Add(new Held(vk, time, thumbKana?.Length ?? 0, Target: true)), LastOutput = new Press(vk, time) };
            return (next, thumbKana is not null ? new KanaStroke(true, 0, thumbKana, KeyLabel(held.Vk) + KeyLabel(vk)) : KanaStroke.Consumed);
        }
        var plain = table.Sequences.GetValueOrDefault($"{vk}");
        // 中指NICOLA: D・K を押したままの文字キーは、ふつうの文字にしておき、先に離したら打ち直す
        if (Layout == KanaLayout.NakayubiNicola)
        {
            var next = WithoutOnRelease();
            // 中指のシフトは最初に押した D・K。重なった文字キーをシフトに選び直さない。
            var shift = next.HeldKeys.Find(key => key.Vk is 0x44 or 0x4B && !key.Target);
            var press = new Held(vk, time, plain?.Length ?? 0, Target: vk is 0x44 or 0x4B && shift is not null);
            if (shift is not null && table.Chords.TryGetValue(($"{shift.Vk}", vk), out var middle))
                press = press with { OnRelease = (middle, shift.Press, press.Emitted + (LastOutput == shift.Press ? shift.Emitted : 0)) };
            next = next with { HeldKeys = next.HeldKeys.Add(press), LastOutput = press.Press };
            return (next, plain is null ? KanaStroke.NotHandled : new KanaStroke(true, 0, plain, KeyLabel(vk)));
        }
        if (plain is null) return (this, KanaStroke.NotHandled);
        return (this with { HeldKeys = HeldKeys.Add(new Held(vk, time, plain.Length)), LastOutput = new Press(vk, time) }, new KanaStroke(true, 0, plain, KeyLabel(vk)));
    }

    /// <summary>
    /// Shift なしで 1 つずつ押して離したキー列 vks を、layout で読んだかな (濁点・半濁点のキーは直前のかなに付ける)。
    /// 配列のキーでないキー・付けられない濁点があれば null。英数状態で打った英字を、かな入力として判定するときに使う。
    /// </summary>
    public static string? Read(KanaLayout layout, IEnumerable<int> vks)
    {
        var engine = new KanaLayoutEngine(layout);
        var kana = new System.Text.StringBuilder();
        foreach (var vk in vks)
        {
            (engine, var stroke) = engine.Down(vk, shift: false, time: 0);
            if (!stroke.Handled) return null;
            kana.Remove(kana.Length - stroke.RemoveLast, stroke.RemoveLast);
            foreach (var c in stroke.Kana)
            {
                if (c is '゛' or '゜')
                {
                    if (kana.Length == 0 || KanaChars.Combine(kana[^1], c) is not { } combined) return null;
                    kana[^1] = combined;
                }
                else kana.Append(c);
            }
            (engine, _) = engine.Up(vk);
        }
        return kana.ToString();
    }

    /// <summary>キーを離した。</summary>
    public (KanaLayoutEngine Next, KanaKeyUp Up) Up(int vk)
    {
        if (HeldKeys.Find(key => key.Vk == vk) is not { } held) return (this, default);
        var next = this with { HeldKeys = HeldKeys.Remove(held) };
        // 中指NICOLA: D・K を押したまま、文字キーを先に離した → シフト面で打ち直す (文字キーと、まだなら D・K の文字を消す)
        if (held.OnRelease is ({ } kana, var shift, var remove) && next.Find(shift) is not null)
        {
            next = next.WithHeld(shift.Vk, key => key with { Emitted = 0, Shifting = true });
            return (next, new KanaKeyUp(false, new KanaStroke(true, remove, kana, KeyLabel(shift.Vk) + KeyLabel(vk))));
        }
        return (next, new KanaKeyUp(IsThumb(vk) && !held.Shifting, KanaStroke.NotHandled));
    }
}
