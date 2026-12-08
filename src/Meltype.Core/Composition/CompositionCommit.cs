// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using System.Collections.Immutable;
using Meltype.Detection;
using Meltype.Libraries.Chars;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>確定する文字の組み立てと学習、確定済みの語の修正。入力の開始・終了は CompositionLifecycle を通す。</summary>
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
        LearnClauses(state, scene.Input, done, env);
        // 確定のログ (今の場面から書く) に、確定する文節だけを出す
        var partial = CompositionLifecycle.Update(state, scene, conversion with { Clauses = [.. conversion.Clauses.Take(conversion.Selected + 1)] });
        if (scene.Input.Reconversion is not null)
        {
            // 残りの文節は、置き換えた文字の後ろに続く通常の未確定入力になる。置き換えた文字を、残りの文節を確定するときの直前の自分の確定として覚える
            CommitReplacingSelection(state, partial, env, ClauseText.Composed(done), "選択していた文字の再変換", noteCommit: true);
        }
        else
        {
            CommitText(state, env, ClauseText.Composed(done), done.All(c => c.IsEnglish), "", chosen: true);
        }
        var input = CompositionLifecycle.Begin(state, env, scene.Input.Learning.Private);
        // 英字を主に入力する設定でも、日本語の文節を含む変換から戻した読みはかなとして扱う
        var text = rest.All(c => c.IsEnglish) ? input.Text : input.Text with { Mode = DisplayMode.Auto };
        foreach (var clause in rest)
        {
            if (clause.IsEnglish)
            {
                text = (clause.Raw ?? clause.Reading).Aggregate(text, CompositionText.Append);
            }
            else
            {
                text = CompositionText.AppendReading(text, clause.Reading);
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
        // 文全体の文節で区切りの案を選び直したら、選んだ案の文節で確定する (選び直したことは chosen に残す)。
        // 案の文 (botと・ボット) を選んだときは、英語 / 日本語を学習しない (LanguageMemory に覚えさせない)。日英判定の精度がまだ低く、
        // 間違えて選んだ案やその場限りの案まで覚えると、次からの判定を崩すため。判定の精度が上がったら、学習するかを見直す。
        // 文節が 1 つの案の、その文節の候補 (Shift+Space で変換した make の まけ) を選んだときは、その文節で選んだときと同じく学習する。
        // 案が 1 つだけで文全体の文節にならなかったときと、同じ候補を選んで学習が変わらないようにするため
        var chosenWhole = conversion?.ChosenClauses is [{ Clause: Clause.Whole, Changed: true }];
        if (scene is CompositionScene.Converting converting)
        {
            conversion = ConversionStart.SplitWholeSentence(converting.Conversion);
            scene = CompositionLifecycle.Update(state, converting, conversion);
        }
        var clauses = conversion?.ChosenClauses;
        // 区間分けの重みで決まらなかった確定の決まり。誤変換の報告をログから読み解けるよう、通った決まりを確定のログに書く (issue #1644)
        var rules = new List<string>();
        var text = clauses is not null ? ClauseText.Composed(clauses) : LiveConversion.CommittedDisplay(input, env);
        if (clauses is null && ShownLettersInEnglishContext(input, env, text) is { } shown)
        {
            text = ComposedText.English(shown);
            rules.Add("英語の文脈なので見えていた英字のまま (#127)");
        }
        var english = clauses is not null ? clauses.All(c => c.IsEnglish) : CompositionText.IsAlphanumericAt(CompositionText.Read(input.Text, env), env, final: true);
        // F6〜F10 で、はっきり英字 / かなを選んで確定した語も、後から確定し直さない。
        var chosen = clauses is not null ? chosenWhole || clauses.Any(c => c.Changed) : input.Text.Mode != DisplayMode.Auto;
        if (input.Reconversion is not null)
        {
            rules.Add("選択していた文字の再変換");
            // 学習の文脈は確定する前のキャレットの前 (確定した文字を入れる前)
            if (clauses is not null) LearnClauses(state, input, clauses, env);
            CommitReplacingSelection(state, scene, env, text + ComposedText.English(suffix), string.Join("、", rules));
            return;
        }
        CompositionSpelling.RecordCorrection(scene, env, text.Text, suffix);
        LearnCommitted(state, input, clauses, env, text, english);
        CommitText(state, env, text + ComposedText.English(suffix), english, CompositionText.Raw(CompositionText.Read(input.Text, env)), chosen, preserveText, string.Join("、", rules));
    }

    /// <summary>
    /// 英語の文脈で英字だけに見えていた入力 (hello mata) なら、見えていた英字。確定するときに判定し直してかなにしない: 見えているとおりに確定する (issue #127)。
    /// 文脈がない単独の語 (mine → みね) は、今までどおり確定時の判定に任せる (null)。
    /// </summary>
    private static string? ShownLettersInEnglishContext(CompositionInput input, CompositionEnv env, ComposedText text) =>
        input.Text.Mode == DisplayMode.Auto && !input.Text.Options.KanaInput && env.Context().PrecedingEnglish == true && LiveConversion.CurrentDisplay(input, env, final: false) is { Length: > 0 } shown &&
        shown.All(char.IsAsciiLetter) && shown != text.Text && text.Text.Any(c => c > 0x7F) ? shown : null;

    /// <summary>確定した入力 (変換した文節 clauses。変換していなければ null) の学習。</summary>
    private static void LearnCommitted(CompositionState state, CompositionInput input, IReadOnlyList<ChosenClause>? clauses, CompositionEnv env, ComposedText text, bool english)
    {
        if (clauses is not null) LearnClauses(state, input, clauses, env);
        else if (CompositionLifecycle.Learning(state, input, env) && !input.Learning.EscReverted)
        {
            env.Output.Learned.Add(new LearningEffect.Language(CompositionText.Read(input.Text, env), CompositionText.Segments(CompositionText.Read(CompositionText.Automatic(input.Text), env), env), CompositionText.LearningContext(env)));
            LearnKanaForm(input, env);
        }
        // 変換していない入力の読みは、英語の区間もかなに読んだもの (hello → へっぉ) なので、英語の区間があれば覚えない
        if (clauses is null ? !HasEnglishSegment(input.Text, env) : clauses.All(CompositionLearning.Learnable))
            RememberPhrase(state, input, env, clauses is not null ? string.Concat(clauses.Select(c => c.IsEnglish ? "" : c.Reading)) : CompositionText.AllKana(CompositionText.Read(input.Text, env), env, final: true), NotationRules.Write(text, env.Settings.Punctuation), english);
    }

    /// <summary>再変換の確定: 入れた文字は、アプリが選択していた文字と置き換える。</summary>
    private static void CommitReplacingSelection(CompositionState state, CompositionScene.WithInput scene, CompositionEnv env, ComposedText text, string rule, bool noteCommit = false)
    {
        LogCommit(scene, env, text.Text, rule);
        CompositionLifecycle.ResetContext(state);
        // NoteCommit は CompositionOutput.Commit の前に呼ぶ (後に呼ぶと env.Output.Commits に入った text が Before に含まれ 2 重に記録される)
        if (noteCommit) CompositionContext.NoteCommit(state, env, 0, text);
        CompositionOutput.Commit(state, env, text);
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
        var parts = new List<string>();
        if (Diagnostics.Log.RecordText) parts.Add($"読み「{CompositionText.AllKana(CompositionText.Read(typed, env), env, final: true)}」");
        // 区切りは、表示に使ったのと同じ計算 (Segments) から取る
        if (typed.Mode == DisplayMode.Auto) parts.Add(CompositionText.ExplainSegments(CompositionText.Read(typed, env), env));
        else parts.Add($"F6〜F10 で選んだ表示 ({typed.Mode})");
        if (scene is CompositionScene.Converting { Conversion.ChosenClauses: var clauses })
            parts.Add("文節 " + string.Join(" | ", clauses.Select(c => (Diagnostics.Log.RecordText ? $"{c.Reading}→{c.Text}" : $"({c.Reading.Length} 文字)") + (c.Changed ? " (選び直した)" : ""))));
        else if (Diagnostics.Log.RecordText && IsKanaMode(typed.Mode))
            parts.Add("形を当てる前の文節 " + string.Join(" | ", CommittedClauses(scene, env).Select(c => $"{c.Reading}→{c.Engine ?? "(英語)"}")));
        if (rule.Length > 0) parts.Add(rule);
        Diagnostics.Log.Decision($"確定: {Diagnostics.Log.Text(CompositionText.Raw(CompositionText.Read(typed, env)))}→{Diagnostics.Log.Text(text)}; {string.Join("; ", parts.Where(p => p.Length > 0))}");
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
        var left = ClausesBeforeForm(input, env, final: true, shownOnly: false).Select(c => c.Clause).ToList();
        if (!IsKanaMode(mode)) return [.. left.Select(c => c with { Text = mode == DisplayMode.Auto ? c.Text : null })];
        var matches = ReadingsMatch(input, env, left);
        return [.. left.Select(c => c with { Text = matches ? KanaForm(mode, c.Reading) : null })];
    }

    /// <summary>
    /// 形を当てる前の文節 (F6〜F8 を押す前の変換。変換していなければ自動の表示のライブ変換) と、日本語の文節か・変換した文節か。
    /// final が false なら、打っている間に見えていた並び (末尾の n は ん にしない)。shownOnly なら変換エンジンに頼まず、見せたライブ変換の答え (1 回の入力の間の控え) だけを使う。
    /// </summary>
    private static List<(CommittedClause Clause, bool Japanese, bool Converted)> ClausesBeforeForm(CompositionInput input, CompositionEnv env, bool final, bool shownOnly) =>
        input.Learning.LeftConversion is { } kept && kept.Raw == input.Text.TypedRaw
            ? [.. kept.Conversion.ChosenClauses.Select(c => (new CommittedClause(c.Reading, c.Engine, c.Text), !c.IsEnglish, !c.IsEnglish))]
            : AutoClauses(input, env, final, shownOnly);

    /// <summary>文節の読みをつなげたものが、入力全体のかなと合うか (合わなければ、文節ごとのかなの形が分からない)。</summary>
    private static bool ReadingsMatch(CompositionInput input, CompositionEnv env, IEnumerable<CommittedClause> clauses) =>
        string.Concat(clauses.Select(c => c.Reading)) == CompositionText.AllKana(CompositionText.Read(input.Text, env), env, final: true);

    /// <summary>
    /// F6〜F8 で入力全体をかなにして確定したとき、日本語の文節が 1 つで、その文節を変換して見せていたなら、見えていた文字と違えばその読みをかなの形で覚える (#1570)。
    /// 文節が 2 つ以上なら、どの文節を直したのか分からないので覚えない (記憶して言ってくれる を F6 にすると、直したい 言って のほかに 記憶 もかなになる)。
    /// 変換していないかな (ライブ変換が OFF・1 拍の区間) は、句読点・数字も入った読みのまま 1 つの文節なので覚えない。読みがかなだけでない文節 (へっぉ、・5きょう) も覚えない。
    /// 見えていた文字に漢字が無ければ (変換エンジンがかなを返した です)、漢字を直したのではないので覚えない。
    /// 見えていた並び (final: false) と、見せたライブ変換の答えだけで決める。確定の並び (final: true) は末尾の n を ん にするので、見えていない かん・かんたん から覚えてしまう。
    /// 見せていない答えを変換エンジンに頼むと、確定のたびに要求が増える。
    /// F8 の半角カタカナは F9・F10 と同じく幅の形なので覚えない。
    /// </summary>
    private static void LearnKanaForm(CompositionInput input, CompositionEnv env)
    {
        var mode = input.Text.Mode;
        if (mode is not (DisplayMode.Hiragana or DisplayMode.Katakana)) return;
        var shown = ClausesBeforeForm(input, env, final: false, shownOnly: true);
        if (shown.Where(c => c.Japanese).ToList() is not [(var clause, _, true)] || !clause.Reading.All(KanaChars.IsHiraganaOrLongMark) ||
            clause.Text?.Any(KanaChars.IsKanji) != true || !ReadingsMatch(input, env, shown.Select(c => c.Clause))) return;
        var kana = KanaForm(mode, clause.Reading);
        if (kana != clause.Text) env.Output.Learned.Add(new LearningEffect.Kana(clause.Reading, kana));
    }

    private static bool IsKanaMode(DisplayMode mode) => mode is DisplayMode.Hiragana or DisplayMode.Katakana or DisplayMode.HalfWidthKatakana;

    private static string KanaForm(DisplayMode mode, string hiragana) => mode switch
    {
        DisplayMode.Katakana => CompositionText.ToKatakana(hiragana),
        DisplayMode.HalfWidthKatakana => CompositionText.ToHalfWidthKatakana(CompositionText.ToKatakana(hiragana)),
        _ => hiragana,
    };

    // 自動の表示の文節: 確定するときと同じ並び (自動の表示で確定したときの文字。F6〜F8 なら当てる前の形)
    private static List<(CommittedClause Clause, bool Japanese, bool Converted)> AutoClauses(CompositionInput input, CompositionEnv env, bool final, bool shownOnly)
    {
        // F6〜F8 の確定は自動の表示の答えを待たずに確定するので、見えていた答え
        var clauses = LiveConversion.AutoClauses(input with { Text = CompositionText.Automatic(input.Text) }, env, final, shownOnly);
        return [.. clauses.Select(c => (c.Committed, c is TypingClause.Japanese, c is TypingClause.Converted))];
    }

    /// <summary>
    /// 保護区間 (メンション・URL・メール・パス) を、自動変換・かな化・幅変換・誤字補正・学習・確定後補正に
    /// 渡さず、打った原文のまま確定する。Space は IME が半角空白を 1 つ足し、Enter は足さない。
    /// </summary>
    internal static void CommitProtected(CompositionState state, CompositionInput input, CompositionEnv env, string suffix)
    {
        // 表示の再計算に依存せず、打った原文そのものを使う (確定条件で区間分けが変わっても記号を変えない)。
        var text = (CompositionText.IsProtectedRaw(CompositionText.Read(input.Text, env)) ? ComposedText.Of(SpanKind.Protected, CompositionText.Raw(CompositionText.Read(input.Text, env))) : LiveConversion.CurrentComposed(input, env, final: true)) + ComposedText.English(suffix);
        CompositionLifecycle.ForgetCorrectable(state);
        // raw を空にして渡し、保護原文を確定後補正・学習の対象にしない (INV-06)。
        CommitText(state, env, text, english: false, preserveText: true, rule: "保護区間 (メンション・URL・メール・パス) で終わるので、打ったまま");
    }

    /// <summary>確定した日本語の語句を、予測変換のために覚える (設定「予測変換」が ON のとき)。</summary>
    private static void RememberPhrase(CompositionState state, CompositionInput input, CompositionEnv env, string reading, string text, bool english)
    {
        if (!english && CompositionLifecycle.Learning(state, input, env) && env.Settings.PredictiveCandidates) env.Output.Learned.Add(new LearningEffect.Phrase(reading, text));
    }

    /// <summary>確定した文節を学習する。設定「ユーザー学習を使う」が OFF なら覚えない (issue #277)</summary>
    /// <remarks>書き換えた文節で元の文字を選んだら、書き換える前の文節として学習する (書き換えた形と、元に戻したことは覚えない)。</remarks>
    private static void LearnClauses(CompositionState state, CompositionInput input, IReadOnlyList<ChosenClause> clauses, CompositionEnv env)
    {
        if (CompositionLifecycle.Learning(state, input, env)) env.Output.Learned.Add(new LearningEffect.Clauses([.. clauses.SelectMany(SplitRewritten)], CompositionText.LearningContext(env)));
    }

    /// <summary>選んだ候補が書き換える前の元の文字なら、書き換える前の文節の並び (選び直していない形)。ほかは選んだ文節のまま。</summary>
    internal static IEnumerable<ChosenClause> SplitRewritten(ChosenClause chosen) =>
        chosen.Clause is Clause.Rewritten rewritten && chosen.Text == rewritten.OriginalText && !rewritten.Built.Take(rewritten.Built.Count - 1).Contains(chosen.Text)
            ? rewritten.Original.Select(c => new ChosenClause(c, ClauseEdit.None))
            : [chosen];

    /// <summary>予測変換の候補を確定する。日本語なら覚え直して、次からより前に出す。</summary>
    internal static void CommitPrediction(CompositionState state, CompositionInput input, CompositionEnv env, Prediction prediction)
    {
        if (!prediction.Text.All(c => c < 0x80) && CompositionLifecycle.Learning(state, input, env))
            env.Output.Learned.Add(new LearningEffect.Prediction(PredictionReading(env, prediction.Text, prediction.Reading), prediction.Text));
        // 最後の文節の続きの候補なら、前の文節 (見えているとおり) とつなげて確定する
        var text = CompositionPredictions.PredictionText(prediction);
        var english = text.Text.All(c => c < 0x80);
        CommitText(state, env, text, english, english ? text.Text : CompositionText.Raw(CompositionText.Read(input.Text, env)), chosen: true);
    }

    /// <summary>予測の候補の読み (前に確定したときの読み)。分からなければ打ちかけの読み。</summary>
    private static string PredictionReading(CompositionEnv env, string prediction, string typed) =>
        env.Services.Predictor?.Phrases?.ReadingOf(prediction, typed) ?? typed;
    private const int MaxCorrectable = 4;

    /// <summary>
    /// 今確定しようとしている語 (raw) で文脈がはっきりしたら、直前に確定した英語とも日本語とも読める語を確定し直す。
    /// 例: 「i」を Space で「胃」にした後に want と打つ → 「I want」、「sushi 」の後に「がすき」 → 「すしがすき」。
    /// </summary>
    private static (int Count, ComposedText Text)? CorrectPreviousCommit(CompositionState state, CompositionEnv env, string raw, bool english)
    {
        var correctable = state.Last.Correctable;
        if (correctable.Count == 0 || !CompositionLifecycle.AutoCorrect(env) || !env.CanDeleteBackward) return null;
        var previous = correctable[^1];
        var correction = !previous.English && english && env.Detector.Words.IsDefinitelyEnglish(raw) ? ToEnglish(correctable, env, raw)
            // 前に英語が続いていた普通の英単語 (Are you の you) は、英文の続きとして打ったもの。後ろが日本語 (すし？) でも日本語に直さない (#265)。
            // 日本語由来の語 (I love sushi + がすき) は、日本語のつもりのことがあるので今までどおり直す。
            : previous.English && !(previous.AfterEnglish && !WordJudge.IsJapaneseOriginWord(previous.Raw.ToLowerInvariant())) && !english && !env.Detector.Words.IsAmbiguousWord(raw) && raw.Any(char.IsAsciiLetter)
                ? ToJapanese(previous, env)
                : null;
        if (correction is not var (targets, replacement)) return null;
        // ユーザーが英字 / かなに直して覚えた語 (F10 で英字にした api) は、覚えたとおりなら書き換えない (issue #124)。
        if (targets.Any(t => CompositionText.LearnedLanguages(env).Get(t.Raw.ToLowerInvariant()) == t.English)) return null;
        var original = string.Concat(targets.Select(t => t.Text.Text));
        if (replacement.Text == original) return null;
        // 直前に確定した語が、今のキャレットの位置に無い (別の場所をクリックした等) ときは書き換えない。
        // 消すつもりの文字がそこに無いので、消すとキャレットの前の別の文字が消えてしまう。
        // 入力欄の文字をその場で読めるホストだけ確かめる (Windows は別のスレッドで後から読むので、古い値で誤って止めない)。
        if (CompositionOutput.RawBefore(env) is { } caretBefore && !caretBefore.EndsWith(NotationRules.Write(ComposedText.Concat(targets.Select(t => t.Text)), env.Settings.Punctuation), StringComparison.Ordinal))
        {
            Diagnostics.Log.Decision($"キャレットの位置が変わっているので確定し直しません: {Diagnostics.Log.Text(original)}");
            CompositionLifecycle.ForgetCorrectable(state);
            return null;
        }

        Diagnostics.Log.Decision($"前後の文脈に合わせて確定し直しました: {Diagnostics.Log.Text(original)}→{Diagnostics.Log.Text(replacement.Text)}");
        // 消して入れ直すのは、続けて確定する文字と一緒に送る (CommitText)。別々に送ると、その間に入れ直した文字と
        // 続けて確定した文字の順番が入れ替わるアプリがある (Are yoよ人間う？: issue #258)
        CompositionLifecycle.ForgetCorrectable(state);
        return (original.Length, replacement);
    }

    /// <summary>
    /// 日本語で確定した語を英語に直す: 代名詞の i は I にし、Space で変換していたなら空白も入れる。
    /// その前にも Space で区切って日本語にした語が続いていれば、まとめて英文に直す (make sure you have)。直さないなら null。
    /// </summary>
    private static (List<CommitRecord> Targets, ComposedText Replacement)? ToEnglish(ImmutableList<CommitRecord> correctable, CompositionEnv env, string raw)
    {
        // 前の語の後ろを Space で区切らずに続けたとき (Enter で確定したときなど) は直さない。英語にすると前の語とつながる (あれ + ON → areON)
        if (!correctable[^1].SpaceIntended) return null;
        var start = correctable.Count - 1;
        while (start > 0 && !correctable[start - 1].English && correctable[start - 1].SpaceIntended) start--;
        var targets = correctable.Skip(start).ToList();
        // 助詞と同じ形の短い語 (to, no) 1 語だけを、大文字で始まる語 (固有名詞) で直すことはしない (Google と Apple は日本語でもよく書く)。
        // 小文字の英単語で英文と分かったとき (let me know、do it) は直す。
        if (targets.Count == 1 && targets[0].Raw.Length <= 2 && targets[0].Raw != "i" && char.IsAsciiLetterUpper(raw.FirstOrDefault(char.IsAsciiLetter))) return null;
        // する の活用のローマ字 (site→して、sita→した) は、後ろが英語でも日本語のまま
        // (site PR → site PR に確定し直さず、して PR を保つ)。Space で変換を始めていた分の空白だけは残す (してPR → して PR)。
        // sure→すれ は英文 (make sure) でも使うので含めない。
        var replacement = targets.Any(t => EngineClauses.IsSuruRomajiKeepJapanese(env, t.Raw))
            ? ComposedText.Concat(targets.Select(t => t.Text + ComposedText.English(t.SpaceIntended ? " " : "")))
            : ComposedText.English(string.Concat(targets.Select(t => (t.Raw == "i" ? "I" : t.Raw) + (t.SpaceIntended ? " " : ""))));
        return (targets, replacement);
    }

    /// <summary>
    /// 英語で確定した語を日本語に直す (Space で空白を入れていたら取る)。ローマ字として読んでもよく使う語の読みにならない語
    /// (issue → いっすえ、api → あぴ) は英語のまま (null。issue #121, #124)。sushi → すし のように、日本語の語として読めるときだけ直す。
    /// </summary>
    private static (List<CommitRecord> Targets, ComposedText Replacement)? ToJapanese(CommitRecord previous, CompositionEnv env)
    {
        var replacement = ComposedText.Kana(env.Detector.Romaji.ConvertLenient(previous.Raw.ToLowerInvariant(), final: true));
        if (env.Services.Lexicon is { } lexicon && !lexicon.IsWord(replacement.Text)) return null;
        return ([previous], replacement);
    }

    /// <summary>カッコの組 (設定「カッコを打ったら中にカーソルを移動」で、確定したら中に入る)。</summary>
    private static readonly HashSet<string> BracketPairs = ["「」", "『』", "（）", "()", "［］", "[]", "｛｝", "{}", "【】", "〈〉", "《》", "〔〕", "\"\"", "“”"];

    /// <summary>確定して入力する。確定した文字列を、次の入力の文脈として覚えておく。</summary>
    internal static void CommitText(CompositionState state, CompositionEnv env, ComposedText text, bool english, string raw = "", bool chosen = false, bool preserveText = false, string rule = "")
    {
        if (state.Scene is CompositionScene.WithInput scene) LogCommit(scene, env, text.Text, rule);
        var spaceIntended = state.Scene is CompositionScene.Converting { Conversion.StartedBy: ConversionTrigger.Space };
        var afterEnglish = env.Context().PrecedingEnglish == true;
        CompositionLifecycle.Finish(state);
        if (text.Length == 0) return;
        var corrected = CorrectPreviousCommit(state, env, raw, english);
        if (!preserveText)
            text = NotationRules.Commit(text, corrected?.Text.Text ?? env.Context().PrecedingText, env.Context().FollowingText, env.Settings);
        // 英語とも日本語とも読める語を、文脈を決めずに (選び直さずに) 確定したときだけ、後で確定し直せるようにしておく。
        if (!chosen && env.Detector.Words.IsAmbiguousWord(raw))
        {
            // 前の語の後に Space で区切って続けたときだけつなげる (それ以外は新しい並び)。
            var correctable = state.Last.Correctable is [.., { SpaceIntended: true }] previous ? previous : [];
            correctable = correctable.Add(new CommitRecord(text, raw, english, spaceIntended, afterEnglish));
            state.Last = state.Last with { Correctable = correctable.Count > MaxCorrectable ? correctable.RemoveAt(0) : correctable };
        }
        else CompositionLifecycle.ForgetCorrectable(state);
        if (corrected is var (count, replacement))
        {
            CompositionContext.NoteCommit(state, env, count, replacement + text);
            CompositionOutput.ReplaceBackward(state, env, count, replacement, text);
        }
        else
        {
            CompositionContext.NoteCommit(state, env, 0, text);
            CompositionOutput.Commit(state, env, text);
        }
        // 設定「カッコを打ったら中にカーソルを移動」: カッコの組だけを確定したら、中に入る (issue #72)。
        // 確定に付けて返す (キーをアプリに通して動かすと、確定に使ったキーまでアプリに通ってしまう: #991・#1353・#1404・#1581)。
        if (env.Settings.CursorIntoBrackets && text.Length == 2 && BracketPairs.Contains(text.Text))
            CompositionOutput.MoveCaretBackward(env, 1);
    }

    private static bool HasEnglishSegment(CompositionTextState text, CompositionEnv env) =>
        text.Mode == DisplayMode.Auto && CompositionText.Segments(CompositionText.Read(text, env), env).Any(s => s.IsEnglish);

    /// <summary>変換ボックスの最後が英語の区間か (Space を空白として扱うか)。</summary>
    internal static bool EndsWithEnglish(CompositionTextState text, CompositionEnv env) =>
        text.Mode == DisplayMode.Auto && CompositionText.Segments(CompositionText.Read(text, env), env) is { Count: > 0 } segments && segments[^1].IsEnglish;
}
