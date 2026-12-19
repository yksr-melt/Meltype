// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Libraries.Chars;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>確定する文字の組み立てと学習。入力の開始・終了は CompositionLifecycle を通す。</summary>
internal static class CompositionCommit
{

    /// <summary>
    /// 選んでいる文節までを確定し、残りの文節は読み (英語の文節は打った英字) を
    /// 未確定の入力として残す (残りは選び直した候補を忘れ、変換前に戻る)。issue #493
    /// </summary>
    internal static void ThroughSelectedClause(CompositionState state, CompositionScene.Converting scene, CompositionEnv env)
    {
        var conversion = scene.Conversion;
        var all = conversion.ChosenClauses;
        if (conversion.Selected == all.Count - 1)
        {
            Commit(state, scene, env);
            return;
        }
        var done = all.Take(conversion.Selected + 1).ToList();
        var rest = all.Skip(conversion.Selected + 1).ToList();
        LearnClauses(scene.Input, done, env);
        // 確定のログ (今の場面から書く) に、確定する文節だけを出す
        var partial = CompositionLifecycle.Update(state, scene, conversion with { Clauses = [.. conversion.Clauses.Take(conversion.Selected + 1)] });
        if (scene.Input.Reconversion is not null)
        {
            // 残りの文節は、置き換えた文字の後ろに続く通常の未確定入力になる。置き換えた文字を、残りの文節を確定するときの直前の自分の確定として覚える
            CommitReplacingSelection(state, partial, env, ChosenClause.Composed(done), "選択していた文字の再変換", noteCommit: true);
        }
        else
        {
            CommitText(state, env, ChosenClause.Composed(done));
        }
        var input = CompositionLifecycle.Begin(state, env, scene.Input.Learning.Private);
        // 英字を主に入力する設定でも、日本語の文節を含む変換から戻した読みはかなとして扱う
        var text = rest.All(c => c.IsEnglish) ? input.Text : input.Text with { Mode = DisplayMode.Auto };
        foreach (var clause in rest)
        {
            if (clause.IsEnglish)
            {
                text = (clause.Raw ?? clause.Reading).Aggregate(text, (s, c) => s.Append(c));
            }
            else
            {
                text = text.AppendReading(clause.Reading);
            }
        }
        CompositionLifecycle.UpdateInput(state, input, input with { Text = text });
    }

    internal static void CommitIfAny(CompositionState state, CompositionEnv env, bool preserveText = false)
    {
        if (state.Scene is CompositionScene.WithInput scene) Commit(state, scene, env, preserveText: preserveText);
    }

    internal static void Commit(CompositionState state, CompositionScene.WithInput scene, CompositionEnv env, string suffix = "", bool preserveText = false)
    {
        var input = scene.Input;
        if (CompositionLifecycle.IsProtectedInput(scene))
        {
            CommitProtected(state, input, env, suffix);
            return;
        }
        var conversion = (scene as CompositionScene.Converting)?.Conversion;
        // 文全体の文節で区切りの案を選び直したら、選んだ案の文節で確定する。
        // 案の文 (botと・ボット) を選んだときは、英語 / 日本語を学習しない (LanguageMemory に覚えさせない)。日英判定の精度がまだ低く、
        // 間違えて選んだ案やその場限りの案まで覚えると、次からの判定を崩すため。判定の精度が上がったら、学習するかを見直す。
        // 文節が 1 つの案の、その文節の候補 (Shift+Space で変換した make の まけ) を選んだときは、その文節で選んだときと同じく学習する。
        // 案が 1 つだけで文全体の文節にならなかったときと、同じ候補を選んで学習が変わらないようにするため
        if (scene is CompositionScene.Converting converting)
        {
            conversion = ConversionStart.SplitWholeSentence(converting.Conversion);
            scene = CompositionLifecycle.Update(state, converting, conversion);
        }
        var clauses = conversion?.ChosenClauses;
        // 区間分けの重みで決まらなかった確定の決まり。誤変換の報告をログから読み解けるよう、通った決まりを確定のログに書く (issue #1644)
        var rules = new List<string>();
        var text = clauses is not null ? ChosenClause.Composed(clauses) : LiveConversion.CommittedDisplay(input.Text, env);
        if (clauses is null && ShownLettersInEnglishContext(input, env, text) is { } shown)
        {
            text = ComposedText.English(shown);
            rules.Add("英語の文脈なので見えていた英字のまま (#127)");
        }
        var english = clauses is not null ? clauses.All(c => c.IsEnglish) : TypedText.Of(input.Text, env).IsAlphanumericAt(final: true);
        if (input.Reconversion is not null)
        {
            rules.Add("選択していた文字の再変換");
            // 学習の文脈は確定する前のキャレットの前 (確定した文字を入れる前)
            if (clauses is not null) LearnClauses(input, clauses, env);
            CommitReplacingSelection(state, scene, env, text + ComposedText.English(suffix), string.Join("、", rules));
            return;
        }
        LearnCommitted(input, clauses, env, text, english);
        CommitText(state, env, text + ComposedText.English(suffix), preserveText, string.Join("、", rules));
    }

    /// <summary>
    /// 英語の文脈で英字だけに見えていた入力 (hello mata) なら、見えていた英字。確定するときに判定し直してかなにしない: 見えているとおりに確定する (issue #127)。
    /// 文脈がない単独の語 (mine → みね) は、今までどおり確定時の判定に任せる (null)。
    /// </summary>
    private static string? ShownLettersInEnglishContext(CompositionInput input, CompositionEnv env, ComposedText text) =>
        input.Text.Mode == DisplayMode.Auto && !input.Text.Options.KanaInput && env.Context().PrecedingEnglish == true && LiveConversion.CurrentDisplay(input.Text, env, final: false) is { Length: > 0 } shown &&
        shown.All(char.IsAsciiLetter) && shown != text.Text && text.Text.Any(c => c > 0x7F) ? shown : null;

    /// <summary>確定した入力 (変換した文節 clauses。変換していなければ null) の学習。</summary>
    private static void LearnCommitted(CompositionInput input, IReadOnlyList<ChosenClause>? clauses, CompositionEnv env, ComposedText text, bool english)
    {
        if (clauses is not null) LearnClauses(input, clauses, env);
        else if (CompositionLifecycle.Learning(input, env) && !input.Learning.EscReverted)
        {
            env.Output.Learned.Add(new LearningEffect.Language(TypedText.Of(input.Text, env), TypedText.Of(input.Text.Automatic(), env).Segments(), env.LearningContext));
            LearnKanaForm(input, env);
        }
        // 変換していない入力の読みは、英語の区間もかなに読んだもの (hello → へっぉ) なので、英語の区間があれば覚えない
        if (clauses is null ? !HasEnglishSegment(input.Text, env) : clauses.All(CompositionLearning.Learnable))
            RememberPhrase(input, env, clauses is not null ? string.Concat(clauses.Select(c => c.IsEnglish ? "" : c.Reading)) : TypedText.Of(input.Text, env).AllKana(final: true), NotationRules.Write(text, env.Settings.Punctuation), english);
    }

    /// <summary>再変換の確定: 入れた文字は、アプリが選択していた文字と置き換える。</summary>
    private static void CommitReplacingSelection(CompositionState state, CompositionScene.WithInput scene, CompositionEnv env, ComposedText text, string rule, bool noteCommit = false)
    {
        LogCommit(scene, env, text.Text, rule);
        CompositionLifecycle.ResetContext(state);
        // NoteCommit は CompositionOutput.Commit の前に呼ぶ (後に呼ぶと env.Output.Commits に入った text が Before に含まれ 2 重に記録される)
        if (noteCommit) CompositionContext.NoteCommit(state, env, text);
        CompositionOutput.Commit(env, text);
        CompositionLifecycle.Finish(state);
    }

    /// <summary>
    /// 確定のたびに、確定した文字と、そう決めた理由 (区切りの重み・次点・文節・通った決まり) を残す (issue #1644)。
    /// 誤変換の報告を、利用者のログから読み解けるようにする。打った文字は設定「ログに入力した文字を残す」に従う。
    /// </summary>
    /// <param name="rule">区切りの重みでは決まらなかった確定の決まりの名前 (#127 で見えていた英字のまま、など)。</param>
    private static void LogCommit(CompositionScene.WithInput scene, CompositionEnv env, string text, string rule)
    {
        var typed = scene.Input.Text;
        var record = env.Settings.LogTypedText;
        var parts = new List<string>();
        if (record) parts.Add($"読み「{TypedText.Of(typed, env).AllKana(final: true)}」");
        // 区切りは、表示に使ったのと同じ計算 (Segments) から取る
        if (typed.Mode == DisplayMode.Auto) parts.Add(TypedText.Of(typed, env).ExplainSegments());
        else parts.Add($"F6〜F10 で選んだ表示 ({typed.Mode})");
        if (scene is CompositionScene.Converting { Conversion.ChosenClauses: var clauses })
            parts.Add("文節 " + string.Join(" | ", clauses.Select(c => (record ? $"{c.Reading}→{c.Text}" : $"({c.Reading.Length} 文字)") + (c.Changed ? " (選び直した)" : ""))));
        else if (record && typed.Mode.IsKana())
            parts.Add("形を当てる前の文節 " + string.Join(" | ", CommittedClauses(scene, env).Select(c => $"{c.Reading}→{c.Engine ?? "(英語)"}")));
        if (rule.Length > 0) parts.Add(rule);
        Diagnostics.Log.Decision($"確定: {Diagnostics.Log.Text(TypedText.Of(typed, env).Raw, record)}→{Diagnostics.Log.Text(text, record)}; {string.Join("; ", parts.Where(p => p.Length > 0))}");
    }

    /// <summary>
    /// 確定する入力の文節ごとの記録 (確定する前に呼ぶ)。変換中なら変換の文節。F6〜F8 で形を当てた入力は、形を当てる前の文節
    /// (F6〜F8 を押す前の変換。変換していなければ自動の表示のライブ変換) に、その形を当てた文字を付ける。
    /// </summary>
    internal static IReadOnlyList<CommittedClause> CommittedClauses(CompositionScene.WithInput scene, CompositionEnv env)
    {
        if (scene is CompositionScene.Converting { Conversion: var conversion }) return [.. conversion.ChosenClauses.Select(c => new CommittedClause(c.Reading, c.Engine, c.Text))];
        var input = scene.Input;
        var mode = input.Text.Mode;
        var left = (input.Learning.LeftConversion is { } kept && kept.Raw == input.Text.TypedRaw ? LeftClauses(kept.Conversion) : AutoClauses(input, env, final: true)).Select(c => c.Clause).ToList();
        if (!mode.IsKana()) return [.. left.Select(c => c with { Text = mode == DisplayMode.Auto ? c.Text : null })];
        var matches = ReadingsMatch(input, env, left);
        return [.. left.Select(c => c with { Text = matches ? TextComposer.Form(mode, c.Reading) : null })];
    }

    /// <summary>F6〜F10 で抜けた変換の文節と、日本語の文節か・変換した文節か。</summary>
    private static List<(CommittedClause Clause, bool Japanese, bool Converted)> LeftClauses(Conversion conversion) =>
        [.. conversion.ChosenClauses.Select(c => (new CommittedClause(c.Reading, c.Engine, c.Text), !c.IsEnglish, !c.IsEnglish))];

    /// <summary>
    /// 自動の表示で見えている文節と、日本語の文節か・変換した文節か。F6〜F10 で形を選ぶときに残し、F6〜F8 で確定したときのかなの学習に使う
    /// (確定のときに読むと、形を選んだ後に届いた、見えていない答えから覚えてしまう)。
    /// 確定の並び (final: true) は末尾の n を ん にするので、見えていない かん・かんたん から覚えてしまう。見えていた並び (final: false) で作る。
    /// </summary>
    internal static IReadOnlyList<(CommittedClause Clause, bool Japanese, bool Converted)> ShownClauses(CompositionInput input, CompositionEnv env) =>
        AutoClauses(input, env, final: false);

    /// <summary>文節の読みをつなげたものが、入力全体のかなと合うか (合わなければ、文節ごとのかなの形が分からない)。</summary>
    private static bool ReadingsMatch(CompositionInput input, CompositionEnv env, IEnumerable<CommittedClause> clauses) =>
        string.Concat(clauses.Select(c => c.Reading)) == TypedText.Of(input.Text, env).AllKana(final: true);

    /// <summary>
    /// F6〜F8 で入力全体をかなにして確定したとき、日本語の文節が 1 つで、その文節を変換して見せていたなら、見えていた文字と違えばその読みをかなの形で覚える (#1570)。
    /// 文節が 2 つ以上なら、どの文節を直したのか分からないので覚えない (記憶して言ってくれる を F6 にすると、直したい 言って のほかに 記憶 もかなになる)。
    /// 変換していないかな (ライブ変換が OFF・1 拍の区間) は、句読点・数字も入った読みのまま 1 つの文節なので覚えない。読みがかなだけでない文節 (へっぉ、・5きょう) も覚えない。
    /// 見えていた文字に漢字が無ければ (変換エンジンがかなを返した です)、漢字を直したのではないので覚えない。
    /// 形を選ぶ前に見えていた並び (変換を抜けたなら変換の文節、自動の表示なら <see cref="ShownClauses"/>) だけで決め、変換エンジンには頼まない。
    /// F8 の半角カタカナは F9・F10 と同じく幅の形なので覚えない。
    /// </summary>
    private static void LearnKanaForm(CompositionInput input, CompositionEnv env)
    {
        var mode = input.Text.Mode;
        if (mode is not (DisplayMode.Hiragana or DisplayMode.Katakana)) return;
        var raw = input.Text.TypedRaw;
        IReadOnlyList<(CommittedClause Clause, bool Japanese, bool Converted)> shown = input.Learning switch
        {
            { LeftConversion: { } kept } when kept.Raw == raw => LeftClauses(kept.Conversion),
            { ShownBeforeForm: { } before } when before.Raw == raw => before.Clauses,
            _ => [],
        };
        if (shown.Where(c => c.Japanese).ToList() is not [(var clause, _, true)] || !clause.Reading.All(KanaChars.IsHiraganaOrLongMark) ||
            clause.Text?.Any(KanaChars.IsKanji) != true || !ReadingsMatch(input, env, shown.Select(c => c.Clause))) return;
        var kana = TextComposer.Form(mode, clause.Reading);
        if (kana != clause.Text) env.Output.Learned.Add(new LearningEffect.Kana(clause.Reading, kana));
    }

    // 自動の表示の文節: 確定するときと同じ並び (自動の表示で確定したときの文字。F6〜F8 なら当てる前の形)
    private static List<(CommittedClause Clause, bool Japanese, bool Converted)> AutoClauses(CompositionInput input, CompositionEnv env, bool final)
    {
        // F6〜F8 の確定は自動の表示の答えを待たずに確定するので、待たない答え
        var clauses = LiveConversion.AutoClauses(input.Text.Automatic(), env, final);
        return [.. clauses.Select(c => (c.Committed, c is TypingClause.Japanese, c is TypingClause.Converted))];
    }

    /// <summary>
    /// 保護区間 (メンション・URL・メール・パス) を、自動変換・かな化・幅変換・誤字補正・学習に
    /// 渡さず、打った原文のまま確定する。Space は IME が半角空白を 1 つ足し、Enter は足さない。
    /// </summary>
    internal static void CommitProtected(CompositionState state, CompositionInput input, CompositionEnv env, string suffix)
    {
        // 表示の再計算に依存せず、打った原文そのものを使う (確定条件で区間分けが変わっても記号を変えない)。
        var typed = TypedText.Of(input.Text, env);
        var text = (typed.IsProtectedRaw() ? ComposedText.Of(SpanKind.Protected, typed.Raw) : LiveConversion.CurrentComposed(input.Text, env, final: true)) + ComposedText.English(suffix);
        CommitText(state, env, text, preserveText: true, rule: "保護区間 (メンション・URL・メール・パス) で終わるので、打ったまま");
    }

    /// <summary>確定した日本語の語句を、予測変換のために覚える (設定「予測変換」が ON のとき)。</summary>
    private static void RememberPhrase(CompositionInput input, CompositionEnv env, string reading, string text, bool english)
    {
        if (!english && CompositionLifecycle.Learning(input, env) && env.Settings.PredictiveCandidates) env.Output.Learned.Add(new LearningEffect.Phrase(reading, text));
    }

    /// <summary>確定した文節を学習する。設定 Settings.LearningEnabled が OFF なら覚えない (issue #277)</summary>
    /// <remarks>書き換えた文節で元の文字を選んだら、書き換える前の文節として学習する (書き換えた形と、元に戻したことは覚えない)。</remarks>
    private static void LearnClauses(CompositionInput input, IReadOnlyList<ChosenClause> clauses, CompositionEnv env)
    {
        if (CompositionLifecycle.Learning(input, env)) env.Output.Learned.Add(new LearningEffect.Clauses([.. clauses.SelectMany(SplitRewritten)], env.LearningContext));
    }

    /// <summary>選んだ候補が書き換える前の元の文字なら、書き換える前の文節の並び (選び直していない形)。ほかは選んだ文節のまま。</summary>
    internal static IEnumerable<ChosenClause> SplitRewritten(ChosenClause chosen) =>
        chosen.Clause is Clause.Rewritten rewritten && chosen.Text == rewritten.OriginalText && !rewritten.Built.Take(rewritten.Built.Count - 1).Contains(chosen.Text)
            ? rewritten.Original.Select(c => new ChosenClause(c, ClauseEdit.None))
            : [chosen];

    /// <summary>予測変換の候補を確定する。日本語なら覚え直して、次からより前に出す。</summary>
    internal static void CommitPrediction(CompositionState state, CompositionInput input, CompositionEnv env, Prediction prediction)
    {
        if (!prediction.Text.All(c => c < 0x80) && CompositionLifecycle.Learning(input, env))
            env.Output.Learned.Add(new LearningEffect.Prediction(PredictionReading(env, prediction.Text, prediction.Reading), prediction.Text));
        // 最後の文節の続きの候補なら、前の文節 (見えているとおり) とつなげて確定する
        var text = CompositionPredictions.PredictionText(prediction);
        CommitText(state, env, text);
    }

    /// <summary>予測の候補の読み (前に確定したときの読み)。分からなければ打ちかけの読み。</summary>
    private static string PredictionReading(CompositionEnv env, string prediction, string typed) =>
        env.Services.Predictor?.Phrases?.ReadingOf(prediction, typed) ?? typed;

    /// <summary>確定して入力する。確定した文字列を、次の入力の文脈として覚えておく。</summary>
    internal static void CommitText(CompositionState state, CompositionEnv env, ComposedText text, bool preserveText = false, string rule = "")
    {
        if (state.Scene is CompositionScene.WithInput scene) LogCommit(scene, env, text.Text, rule);
        CompositionLifecycle.Finish(state);
        if (text.Length == 0) return;
        if (!preserveText)
            text = NotationRules.Commit(text, env.Context().PrecedingText, env.Context().FollowingText, env.Settings);
        CompositionContext.NoteCommit(state, env, text);
        CompositionOutput.Commit(env, text);
        // 設定「カッコを打ったら中にカーソルを移動」: カッコの組だけを確定したら、中に入る (issue #72)。
        // 確定に付けて返す (キーをアプリに通して動かすと、確定に使ったキーまでアプリに通ってしまう: #991・#1353・#1404・#1581)。
        if (env.Settings.CursorIntoBrackets && BracketCandidates.IsEmptyPair(text.Text))
            CompositionOutput.MoveCaretBackward(env, 1);
    }

    private static bool HasEnglishSegment(CompositionTextState text, CompositionEnv env) =>
        text.Mode == DisplayMode.Auto && TypedText.Of(text, env).Segments().Any(s => s.IsEnglish);

    /// <summary>変換ボックスの最後が英語の区間か (Space を空白として扱うか)。</summary>
    internal static bool EndsWithEnglish(CompositionTextState text, CompositionEnv env) =>
        text.Mode == DisplayMode.Auto && TypedText.Of(text, env).Segments() is { Count: > 0 } segments && segments[^1].IsEnglish;
}
