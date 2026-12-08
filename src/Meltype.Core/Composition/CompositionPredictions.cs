// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Conversion.Utility;
using Meltype.Learning;
using Meltype.Libraries.Chars;
using Meltype.Notation;
using Meltype.Rewriting;

namespace Meltype.Composition;

/// <summary>打っている間の予測変換の候補を作り、選ぶ。</summary>
internal static class CompositionPredictions
{
    /// <summary>
    /// 予測変換の候補を、今の打ちかけから作り直した入力 (作り直さなくていいなら input)。打った内容が変わったら選んでいた候補は戻す。
    /// もしかして・手動の提案があるときは、Tab をそちらに使うので出さない。direct は英数 (<see cref="CompositionState.Direct"/>) か。
    /// </summary>
    internal static CompositionInput WithPredictions(CompositionInput input, CompositionEnv env, bool direct, bool blocked)
    {
        // 出さないときは覚えない (同じ打ちかけのまま出せるようになったら、作り直す)
        if (blocked) return input.Predictions is null ? input : input with { Predictions = null };
        var key = PredictionKey(input);
        return input.Predictions?.Key == key ? input : input with { Predictions = new PredictionList(key, BuildPredictions(input, env, direct)) };
    }

    private static List<Prediction> BuildPredictions(CompositionInput input, CompositionEnv env, bool direct)
    {
        if (!env.Settings.PredictiveCandidates || input.Text.Mode != DisplayMode.Auto) return [];
        var read = CompositionText.Read(input.Text, env);
        var raw = CompositionText.Raw(read);
        if (env.Services.Predictor is not { } predictor) return [];
        IEnumerable<string> PredictEnglish() => Predictor.PredictEnglish(raw).Select(w => RewriteRules.Word(w, env.Rewriting).Text);
        var predictions = new List<Prediction>();
        void Add(IEnumerable<string> words, string before, string reading)
        {
            foreach (var word in words)
            {
                if (predictions.Count < Predictor.MaxPredictions && !predictions.Any(p => p.Text == word)) predictions.Add(new Prediction(word, before, reading));
            }
        }
        var alphanumeric = CompositionText.IsAlphanumeric(read, env);
        var kana = alphanumeric ? "" : CompositionText.AllKana(read, env, final: false);
        var japanese = !alphanumeric && kana.All(KanaChars.IsHiraganaOrLongMark);
        // ユーティリティ変換の、予測にも出す候補 (ver・ばーじょん → Meltype の版) を先頭にする
        Add(UtilityConversions.Predictions(Sentences.UtilityInputOf(input.Text, env, japanese ? kana : null, direct)), "", japanese ? kana : raw);
        if (alphanumeric)
        {
            // 英単語 1 語の打ちかけ (decis → decisions)
            if (raw.All(char.IsAsciiLetter)) Add(PredictEnglish(), "", raw);
            return predictions;
        }
        if (japanese)
        {
            foreach (var (before, reading, heads) in PredictionStarts(input, env, kana))
            {
                // 最後の文節の続きは、その文節の文字か読みで始まる候補だけ (たんいをとる → 単位をトルコ料理 のような、前とつながらない候補を出さない)
                IEnumerable<string> Connected(IEnumerable<string> words) =>
                    heads.Length == 0 ? words : words.Where(w => heads.Any(h => w.StartsWith(h, StringComparison.Ordinal)));
                Add(Connected(predictor.PredictJapanese(reading)), before, reading);
                // 英字で書く社名・サービス名 (しゃお → Xiaomi)。日本語の予測の後ろに足す
                if (env.Settings.EnglishNamePredictions) Add(Connected(Predictor.PredictEnglishNames(reading)), before, reading);
            }
        }
        // 長い英単語は、打ち終わるまでローマ字として見えていることがある (decis → でしs)。英字だけを 4 文字以上打っていれば英単語の続きも出す
        if (raw.Length >= 4 && raw.All(char.IsAsciiLetter)) Add(PredictEnglish(), "", raw);
        return predictions;
    }

    /// <summary>
    /// 予測変換で続きを探す読み: 読み全体と、見えている文節の並び (<see cref="LiveConversion.AutoClauses"/>) の最後の文節。
    /// 読み全体の続きだけだと、前に確定したのと同じ語句を頭から打たないと候補が出ない。
    /// 最後の文節の続きの候補を選んだときは、前の文節は見えているとおりに残す (たんいをとる → 単位を + 取ることができる)。
    /// Heads は、最後の文節の続きの候補が始まっていないといけない文字 (文節の文字と読み)。読み全体では空
    /// </summary>
    private static List<(string Before, string Reading, string[] Heads)> PredictionStarts(CompositionInput input, CompositionEnv env, string kana)
    {
        var starts = new List<(string Before, string Reading, string[] Heads)> { ("", kana, []) };
        // ライブ変換が OFF のときは、文節に区切らずに読み全体の続きだけを探す
        if (!env.Settings.LiveConversion) return starts;
        if (LiveConversion.AutoClauses(input.Text, env, final: false) is not [_, _, ..] clauses || clauses[^1] is not TypingClause.Japanese last) return starts;
        var text = last is TypingClause.Converted converted ? converted.Text : last.Reading;
        // 見えている文字の終わりが最後の文節 (変換した文字か、変換していない読み) のときだけ。
        // 英語として見せている所があるときなどは、前に残す文字が分からないので読み全体の続きだけにする
        var display = LiveConversion.CurrentDisplay(input.Text, env, final: false);
        var shown = display.EndsWith(text, StringComparison.Ordinal) ? text : display.EndsWith(last.Reading, StringComparison.Ordinal) ? last.Reading : null;
        if (shown is not null) starts.Add((display[..^shown.Length], last.Reading, [text, last.Reading]));
        return starts;
    }

    private static string PredictionKey(CompositionInput input) => input.Text.TypedRaw + "\u0001" + input.Text.Mode;

    /// <summary>今の打ちかけの予測の候補を持つ入力 (キーをまとめて処理しているときにも、打った内容に合わせて作り直す)。</summary>
    internal static CompositionInput WithCurrentPredictions(CompositionInput input, CompositionEnv env, bool direct) => WithPredictions(input, env, direct, blocked: false);

    /// <summary>Tab で選んでいる予測の候補 (打った内容が選んだときのままのときだけ)。</summary>
    internal static Prediction? SelectedPrediction(CompositionInput input) =>
        input.Predictions is { Index: >= 0 } p && p.Index < p.Items.Count && p.Key == PredictionKey(input) ? p.Items[p.Index] : null;

    /// <summary>予測の候補を、前の文節 (見えている文字) とつなげた文字。どちらも打った句読点は無い (予測はひらがなだけの読みで出し、語句は確定した文字のまま覚えている)。</summary>
    internal static ComposedText PredictionText(Prediction prediction) =>
        ComposedText.Of(SpanKind.Japanese, prediction.Before) + ComposedText.Of(prediction.Text.All(c => c < 0x80) ? SpanKind.English : SpanKind.Japanese, prediction.Text);
}
