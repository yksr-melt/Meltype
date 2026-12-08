// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Conversion.Engines;
using Meltype.Libraries.Chars;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>変換中に文節の区切りを動かし (Shift+←→)、区切り直した文節を読み直す。</summary>
internal static class ClauseResize
{
    /// <summary>
    /// Shift+→ / Shift+←: 選択中の文節を 1 文字伸ばす / 縮める。はみ出した・空いた分は次の文節とやり取りし、
    /// 変わった文節は読みから変換し直す。
    /// 英語の文節との区切りを動かすときは、英語の文節を打ったローマ字のかなで日本語の文節に読み直してからやり取りする
    /// (みー|thin|ぐ の みー を伸ばす → みーて|ぃん|ぐ)。縮めて空いた分は、後ろが英語の文節なら英語の文節はそのままにして間に新しい文節を作る。
    /// </summary>
    internal static Conversion Resize(CompositionInput input, Conversion conversion, CompositionEnv env, int delta)
    {
        conversion = ConversionStart.SplitWholeSentence(conversion);
        var clauses = conversion.Clauses.ToList();
        var selected = conversion.Selected;
        var current = clauses[selected];
        var next = selected + 1 < clauses.Count ? clauses[selected + 1] : null;
        // 1 つのまとまりの文節 (ユーティリティ変換の Replace の空の括弧のペア・書き換えた文節) は、区切りを動かさない。書き換えた文節には、前の文節を伸ばしても食い込まない。
        // 動かさないときは区切りを動かしたことにしない (後から届いた答えを当て続ける)
        if (current.IsUnit || delta > 0 && next is Clause.Rewritten) return conversion;
        conversion = conversion with { Edits = conversion.Edits with { Resized = true } };
        if (Unmovable(current, next, delta)) return conversion;

        var currentReading = current.IsEnglish ? current.Kana! : current.Reading;
        // 縮めて空いた分は、後ろが記号・書き換えた文節・英語の文節なら、その文節はそのままにして間に新しい文節を作る
        if (delta < 0 && next is not null && (IsFixed(next) || next is Clause.Rewritten || next.IsEnglish)) next = null;
        var nextReading = next is null ? "" : next.IsEnglish ? next.Kana! : next.Reading;

        // 英語との区切りが 1 音の途中にあると (pond|あし の da)、別々に読んだかなをつないでも打った語にならない (ぽんdあし) ので、まとめて読み直す (issue #2230)
        var reading = ReadTogether(input, clauses, env, selected, next is null ? 1 : 2) ?? currentReading + nextReading;
        var kept = currentReading.AsSpan().CommonPrefixLength(reading);
        var boundary = delta > 0 ? Math.Min(kept + 1, reading.Length) : Math.Min(kept, currentReading.Length - 1);
        if (boundary == 0) return conversion;
        return Rebuild(input, conversion, env, clauses, selected, next is not null, reading, boundary);
    }

    /// <summary>
    /// 区切りを動かせないか。英語の文節を日本語に読み直せないときは、英語の文節を読み直さずにそのままにする。
    /// 打った句読点と記号は、いつもそれだけの文節 (SplitAtMarks・ConvertJapaneseSegment) のままにする。
    /// </summary>
    private static bool Unmovable(Clause current, Clause? next, int delta) =>
        current.IsEnglish && !CanReadAsJapanese(current) || IsFixed(current) ||
        delta > 0 && (next is null || IsFixed(next) || next.IsEnglish && !CanReadAsJapanese(next));

    /// <summary>打った句読点だけの文節か、打った記号の文節。</summary>
    private static bool IsFixed(Clause clause) => IsMarks(clause) || EngineClauses.IsSymbols(clause);

    /// <summary>
    /// 選んでいる文節を reading[..boundary] で、残りを次の文節として変換し直した変換。joinsNext なら、次の文節の読みも reading に入れて読み直した。
    /// 読み直した文節の打った記号の幅も、文節を作るときと同じく並び全体で決める。
    /// </summary>
    private static Conversion Rebuild(CompositionInput input, Conversion conversion, CompositionEnv env, List<Clause> clauses, int selected, bool joinsNext, string reading, int boundary)
    {
        clauses[selected] = Reconvert(input, clauses, conversion, env, selected, reading[..boundary]);
        if (joinsNext) clauses.RemoveAt(selected + 1);
        if (boundary < reading.Length) clauses.Insert(selected + 1, Reconvert(input, clauses, conversion, env, selected + 1, reading[boundary..]));
        var decided = EngineClauses.WithSymbolWidths(input.Text, env, clauses);
        for (var i = 0; i < clauses.Count; i++)
            if (!conversion.Clauses.Contains(clauses[i])) clauses[i] = decided[i];
        var reconverted = clauses.Where(c => !conversion.Clauses.Contains(c)).ToHashSet();
        return RestoreRaw(input, conversion with { Clauses = clauses }, env, reconverted);
    }

    /// <summary>
    /// 文節の区切りを動かすと Reconvert が Raw を消すので、文節ごとの打った英字を取り直す (F9 / F10 が選んだ文節だけに効くのに要る)。
    /// 英語の文節は Kana (打った英字をローマ字として読んだかな) の長さ分、日本語の文節は Reading の長さ分を、文全体のかなの上で数える。
    /// 英語の文節に Kana が無い (保護区間など) ときは位置が決まらないので、取り直さない。
    /// 読み直した文節 reconverted には、打った英字が決まってから、文節を作るときと同じ候補 (<see cref="ClauseCandidates.WithTypedCandidates"/>) を足す。
    /// </summary>
    private static Conversion RestoreRaw(CompositionInput input, Conversion conversion, CompositionEnv env, HashSet<Clause> reconverted)
    {
        var clauses = conversion.Clauses;
        var raws = clauses.Any(c => c.IsEnglish && c.Kana is null) ? null
            : CompositionText.RawForKanas(CompositionText.Read(input.Text, env), env, [.. clauses.Select(c => c.IsEnglish ? c.Kana! : c.Reading)]);
        for (var i = 0; i < clauses.Count; i++)
        {
            var clause = raws is not null && !clauses[i].IsEnglish ? clauses[i] with { Raw = raws[i] } : clauses[i];
            if (reconverted.Contains(clauses[i])) clause = ClauseCandidates.WithTypedCandidates(input.Text, env, clause);
            if (clause.Raw != clauses[i].Raw || !clause.Built.SequenceEqual(clauses[i].Built) || !clause.Translations.SetEquals(clauses[i].Translations))
                conversion = conversion.Replace(clauses[i], clause);
        }
        return conversion;
    }

    /// <summary>index から count 個の文節の打った英字を、まとめてローマ字として読んだかな。打った英字の分からない文節 (1 音の途中で区切った文節・かな入力) があれば null。</summary>
    private static string? ReadTogether(CompositionInput input, List<Clause> clauses, CompositionEnv env, int index, int count)
    {
        // 英語の文節の読みは、打った英字
        var raws = clauses.Take(index + count).Select(c => c.IsEnglish ? c.Reading : c.Raw).ToList();
        if (raws.Any(raw => raw is null)) return null;
        return CompositionText.KanaForSegment(CompositionText.Read(input.Text, env), env,
            [new(IsEnglish: false, "", string.Concat(raws.Take(index))), new(IsEnglish: false, "", string.Concat(raws.Skip(index)))], 1);
    }

    private static bool IsMarks(Clause clause) => !clause.IsEnglish && clause.Reading.All(ComposedText.IsMark);

    private static bool CanReadAsJapanese(Clause clause) => clause is { IsEnglish: true, Kana: { } kana } && kana.Any(KanaChars.IsKana);

    /// <summary>
    /// index の文節を、読み reading だけで変換し直した新しい日本語の文節にする (選んでいた候補や、前の読みの変換結果は引き継がない)。
    /// 文脈は、変換ボックスの中でその文節より前に見えている文字まで。
    /// 候補の一覧は文節を選んだときに新しい読みで取り直し、打った英字は RestoreRaw が取り直す。
    /// </summary>
    private static Clause Reconvert(CompositionInput input, List<Clause> clauses, Conversion conversion, CompositionEnv env, int index, string reading)
    {
        var before = string.Concat(clauses.Take(index).Select(c => conversion.Chosen(c).Text));
        var (converted, zenzai) = EngineClauses.ConvertWithAttribution(env, reading, EngineClauses.SegmentBefore(env, before), ConversionUse.Sentence);
        Clause clause = new Clause.Japanese(reading, ClauseCandidates.CandidateList(env, reading, inContext: null, standalone: converted))
        {
            EngineAnswer = converted,
            Zenzai = zenzai,
        };
        if (env.Learning.LearnedConversion(clause.Reading) is { } learned) clause = ClauseCandidates.Prefer(clause, learned);
        return EngineClauses.KeepTypedSymbols(input.Text, clause, clause.Reading);
    }
}
