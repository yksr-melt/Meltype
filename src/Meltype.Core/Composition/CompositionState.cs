// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Diagnostics;
using Meltype.Engine;
using Meltype.Input;
using Meltype.Learning;
using Meltype.Notation;
using Meltype.Rewriting;
using System.Collections.Immutable;

namespace Meltype.Composition;

/// <summary>入力中の文字列の処理 (<see cref="CompositionText"/>) が使う、入力欄の状態でないもの (判定器・入力欄のアプリの設定)。</summary>
internal record TextEnv(CompositionDetector Detector, Config.Settings Settings, ConversionHistory? History = null, LanguageMemory? Languages = null)
{
    /// <summary>打った英字を読み直す断片なら、読み直す元の入力 (<see cref="CompositionText.FragmentEnv"/>)。断片でなければ null。</summary>
    public FragmentOrigin? Fragment { get; init; }

    /// <summary>コードの入力欄の文字列リテラルの中か (require('jquery') などの識別子を自動で大文字にしない)。</summary>
    public bool CodeString { get; init; }

    /// <summary>入力欄の文脈。使うたびに、そのときの入力欄の文字と自分の確定の記録から決める (<see cref="CompositionContext.ContextOf"/>)。</summary>
    public required Func<TextContext> Context { get; init; }

    /// <summary>
    /// すべて小文字で打った英単語を、自動で正しい大文字小文字に直した形 (iphone → iPhone、iphone's → iPhone's)。直さないなら null。
    /// コードの文字列の中 (require('jquery')) や、ユーザーが小文字で確定して覚えた語は直さない。
    /// </summary>
    internal string? ProperNoun(string raw)
    {
        if (CodeString) return null;
        var stem = raw.EndsWith("'s", StringComparison.Ordinal) ? raw[..^2] : raw;
        if (History?.Get(stem) == stem) return null;
        return Detector.ProperNouns.AutoCanonical(raw);
    }

    /// <summary>書き換えの規則に渡す文脈。</summary>
    internal TypedContext Rewriting => new(ProperNoun);
}

/// <summary>
/// 入力欄の文脈。PrecedingText・FollowingText はキャレットの前後の確定済みの文字列 (変換エンジンに渡す・英単語の前後の空白を決める)。
/// PrecedingEnglish・FollowingEnglish は、前・後ろの文字が英語なら true、日本語なら false、分からなければ null。英語とも日本語とも読める語 (sushi など) の扱いを決める。
/// PrecedingEnglishSentence は、キャレットの前が英文の途中 ("I want ") か。日本語の文の中の英単語 (GitHub の) より強い英語の根拠。
/// PrecedingEnglishName は、キャレットの前が名前を言う英文 ("my name is ") か。
/// </summary>
internal sealed record TextContext(string? PrecedingText, bool? PrecedingEnglish, bool PrecedingEnglishSentence, bool PrecedingEnglishName, string? FollowingText, bool? FollowingEnglish)
{
    public static readonly TextContext None = new(null, null, false, false, null, null);

    /// <summary>キャレットの前が空白で終わる英語 ("Hello "・"GitHub ") か。英単語を確定したすぐ後 ("GitHub") は含まない。</summary>
    public bool EndsWithEnglishAndSpace => PrecedingEnglish == true && PrecedingText is [.., ' '];
}

/// <summary>打った英字を読み直す断片が、読み直す元の入力から引き継ぐもの。Languages は元の入力で使う英語 / 日本語の学習。</summary>
internal sealed record FragmentOrigin(LanguageLearning Languages);

/// <summary>
/// 変換ボックスの処理が使う、入力欄の状態でないもの (判定器・変換エンジン・辞書・学習データ・入力欄のアプリの設定・OS の機能)。出来事ごとに作って渡す。
/// </summary>
internal sealed record CompositionEnv(CompositionDetector Detector, IKanjiConverter Converter, CompositionServices Services, Config.Settings Settings)
    : TextEnv(Detector, Settings, Services.History, Services.Languages)
{
    public CompositionLearning Learning { get; } = new(Services, Settings.LogTypedText, Detector.ProperNouns);

    /// <summary>
    /// 変換エンジンの答えを後から受け取れるフロント (<see cref="IKanjiConverter.ResultReady"/> を受けて <see cref="CompositionController.RefreshConversion"/> を呼ぶ) か。
    /// false なら答えるまで待つ (--repro・--self-test)。
    /// </summary>
    public bool LateResults { get; init; }

    /// <summary>フロントが入力中の文節の候補も出すか。</summary>
    public bool ShowTypingCandidates { get; init; }

    /// <summary>変換エンジンの答えを待ってよい時刻 (<see cref="ConversionRequest.Deadline"/>)。</summary>
    public long Deadline { get; init; } = long.MaxValue;

    /// <summary>前の出来事までに出した表示 (隠したら null)。表示を作り直さない出来事は、この表示を返す。持つのはホスト (<see cref="Ime.ImeSessionState.ShownView"/>)。</summary>
    public CompositionView? Shown { get; init; }

    /// <summary>この出来事の出力。env を作り直す (<c>with</c>) と同じ出力を共有する。</summary>
    public EventOutput Output { get; init; } = new();

    /// <summary>入力を覚えないように求める入力欄か。その欄で扱った未確定入力は、欄を離れて確定しても学習しない (<see cref="CompositionInput.Private"/>)。</summary>
    public bool PrivateField { get; init; }

    /// <summary>Space・確定の応答を待つ時間。TSF の DLL の応答期限 (800ms) より短くする。</summary>
    private const int InputBudgetMs = 400;

    internal CompositionEnv WaitingForInput() => LateResults ? this with { Deadline = Environment.TickCount64 + InputBudgetMs } : this;

    /// <summary>ライブ変換では待たない。後から結果を受け取れないフロントは、今までどおり待つ。</summary>
    internal CompositionEnv WithoutWaiting() => LateResults ? this with { Deadline = 0 } : this;

    /// <summary>
    /// 英数状態で打ち始めた文字がローマ字 (日本語) かを判定する。null なら英数状態では判定しない。
    /// 引数は (打った英字, もう続きが無いか)。
    /// </summary>
    public Func<string, bool, Verdict>? ClassifyDirect { get; init; }

    /// <summary>文字に使わずに離した親指キーの、もとの働き (変換・無変換) をしているか。かな配列を通さない。</summary>
    public bool BypassKanaLayout { get; init; }

    /// <summary>フロントが送ってきた、キャレットの前の確定済みの文字 (この出来事の前のもの。読めなければ null)。</summary>
    public string? Before { get; init; }

    /// <summary>今回の打鍵で実際に読めた前文。前の文字を安全に置き換えられる場合に限る。</summary>
    public string? EditableBefore { get; init; }

    /// <summary>フロントが送ってきた、キャレットの後ろの確定済みの文字 (読めなければ null)。</summary>
    public string? After { get; init; }

    /// <summary>入力欄で選んでいる文字 (変換キーで再変換する。フロントが送ってきたもの)。</summary>
    public string? Selection { get; init; }

    /// <summary>このキーで始める入力の、打ち始めの / を中黒 (・) にするか (<see cref="CompositionTextState.SlashAtStart"/>)。</summary>
    public bool SlashAtStart { get; init; }

    /// <summary>ライブ変換の控え (<see cref="CompositionState.LiveCache"/>)。</summary>
    public required Dictionary<string, List<TypingClause.Japanese>> LiveCache { get; init; }

    /// <summary>
    /// 入力欄の確定済みの文字を消せるか。消せない入力欄 (Linux で周りの文字の削除に対応していないアプリ) では、
    /// 確定し直すと元の文字が残ったまま書き足されてしまう (api → apiあぴ) ので、確定し直さない。
    /// </summary>
    public bool CanDeleteBackward { get; init; } = true;

    /// <summary>出来事を処理する時刻 (ミリ秒)。</summary>
    public long NowMs { get; init; }

    /// <summary>漢字かな交じりの文の読み (再変換)。分からなければ null。</summary>
    public Func<string, string?> ReadingOf { get; init; } = _ => null;

    /// <summary>
    /// クリップボードの文字 (設定「クリップボードの文字を変換候補に出す」のときだけ、変換した瞬間に 1 回読む)。
    /// 読めない・文字ではない・履歴に残さない印がある (パスワード管理ソフトなど) ときは null。
    /// </summary>
    public Func<string?> Clipboard { get; init; } = () => null;

    /// <summary>今再生している曲 (曲名・アーティスト。「なう」の候補に出す。issue #1400)。読めない・再生していなければ null。</summary>
    public Func<(string Title, string Artist)?> NowPlaying { get; init; } = () => null;

    /// <summary>Windows に登録されている、別のビルドの Meltype IME の版 (<see cref="Ime.IImeEnvironment.OtherTipVersion"/>。「ばーじょん」の候補に出す)。</summary>
    public Func<string?> OtherTipVersion { get; init; } = () => null;

    /// <summary>
    /// ユーザーが自動の判定を自分で直して確定したとき (F6〜F10 で英字 / かなにした、変換の候補から打ったままの英字・日本語を選んだ)。
    /// 誤判定の報告 (設定アプリの「直した誤判定を報告」) に使う。記録を作るだけで、どこにも送らない (issue #284)。
    /// </summary>
    public Action<Correction>? Corrected { get; init; }
}

/// <summary>
/// 物理キーの層 (出来事をまたいで残す)。KanaLayout はかな配列 (JIS かな以外。設定が変わったら作り直す) の打鍵、
/// Pressed は押したキー (離したことを受け取るまで。親指シフトの親指キーを、文字に使わずに離したかを見る)、
/// LastPress は最後に押したキー (文字に使わずに離した親指キーのもとの働きは、このキーの修飾キーで処理する)。
/// </summary>
internal sealed record KeyLayer(KanaLayoutEngine KanaLayout, ImmutableHashSet<int> Pressed, KeyPress LastPress)
{
    public static readonly KeyLayer Initial = new(new KanaLayoutEngine(Input.KanaLayout.Jis), [], default);

    /// <summary>親指キーを押したままか。離したことを受け取るまで、変換ボックスが空でもキーを受け取り続ける (文頭で親指キーだけを押したとき)。</summary>
    public bool Holding => KanaLayout.ThumbHeld;

    /// <summary>かな配列の前置シフトの打ちかけを忘れたもの。</summary>
    public KeyLayer WithoutPending() => this with { KanaLayout = KanaLayout.WithoutPending() };

    /// <summary>キーを押した (受け取らなかったキーも、修飾キーは覚える)。captured なら、離したことを受け取るまで押したキーに入れる。</summary>
    public KeyLayer Press(KeyPress key, bool captured) => this with { LastPress = key, Pressed = captured ? Pressed.Add(key.Vk) : Pressed };

    /// <summary>キーを離した。Pressed は、そのキーを押したことを受け取っていたか。</summary>
    public (KeyLayer Keys, bool Pressed) Release(int vk) => (this with { Pressed = Pressed.Remove(vk) }, Pressed.Contains(vk));

    /// <summary>かな配列を layout にしたもの (変わったら打ちかけを捨てて作り直す)。</summary>
    public KeyLayer WithLayout(Input.KanaLayout layout) => KanaLayout.Layout == layout ? this : this with { KanaLayout = new KanaLayoutEngine(layout) };

    /// <summary>出来事の最後。キーを受け取り続けていなければ (captured でも <see cref="Holding"/> でもなければ)、押したキーを忘れる。</summary>
    public KeyLayer AfterEvent(bool captured) => captured || Holding ? this : this with { Pressed = [] };
}

internal enum ConversionTrigger { Other, Space, Tab, WrapSelection }

/// <summary>自分の確定の記録。Shown は確定したときにフロントが渡したキャレットの前の文字 (読めなければ null)、Text は確定した後のキャレットの前の文字 (末尾の 20 文字まで)。</summary>
internal sealed record OwnCommit(string? Shown, string Text);

/// <summary>
/// 直前の確定 (出来事をまたいで残す)。
/// Own は最後の確定の記録で、キャレットの前が読めないときと、確定がまだ入っていないときの文脈に使う (<see cref="CompositionContext.ContextOf"/>)。
/// Correctable は続けて確定した、英語とも日本語とも読める語 (古い順)。make sure you → have で全部英語に直す。
/// Committed は続けて確定した文字の終わりの部分 (確定し直しで消す文字を、フロントで確かめられるように)。
/// </summary>
internal sealed record LastCommit(OwnCommit? Own, ImmutableList<CommitRecord> Correctable, string Committed)
{
    public static readonly LastCommit None = new(null, [], "");
}

/// <summary>
/// 1 回の変換 (Space などで始めてから、確定するか取り消すまで) の値。書き換えず、操作のたびに新しい値を作る。
/// 文の案 (<see cref="Clauses"/>: 変換エンジンの答えから作った文節の並び) と、ユーザーの操作 (<see cref="Edits"/>) に分けて持つ。
/// 区切りを動かしたときは、変換し直した文節の並びを新しい文の案にする (並びを区切りの位置から毎回作り直すと、変換エンジンへの要求が増える)。
/// </summary>
/// <param name="StartedBy">
/// 変換を始めたキー。Space なら語の後に空白を打とうとした、とも取れる (確定し直して英語にするときに空白を足す)。
/// Tab なら変換中の Tab で候補を送る (issue #219)。
/// </param>
/// <param name="PreferJapanese">Shift+Space で、英語と判定した語もローマ字として読んで変換した。届いた答えで作り直すときも同じにする。</param>
internal sealed record Conversion(IReadOnlyList<Clause> Clauses, ConversionTrigger StartedBy, bool PreferJapanese, ConversionEdits Edits)
{
    public Conversion(IReadOnlyList<Clause> clauses, ConversionTrigger startedBy, bool preferJapanese, int selected = 0)
        : this(clauses, startedBy, preferJapanese, new ConversionEdits(selected, false, ImmutableDictionary<Clause, ClauseEdit>.Empty.WithComparers(ReferenceEqualityComparer.Instance))) { }

    /// <summary>
    /// 文節を選んだときに、変換エンジンの候補の一覧を文節の候補 (<see cref="Clause.Built"/>) に入れた並び (<see cref="ClauseCandidates.ExpandSelected"/>)。
    /// 変換エンジンから届いた一覧なので、ユーザーの操作 (<see cref="Edits"/>) でなく変換の側に、文節の参照ごとに持つ。文全体の文節の案の中の文節の一覧も入る。
    /// </summary>
    public ImmutableDictionary<Clause, IReadOnlyList<string>> Expansions { get; init; } = ImmutableDictionary<Clause, IReadOnlyList<string>>.Empty.WithComparers(ReferenceEqualityComparer.Instance);

    /// <summary>選んでいる文節の番号。</summary>
    public int Selected => Edits.Selected;

    /// <summary>index の文節に、ユーザーの操作を当てたもの。</summary>
    public ChosenClause Chosen(int index) => Chosen(Clauses[index]);

    /// <summary>clause に、ユーザーの操作と変換エンジンの一覧を当てたもの。</summary>
    public ChosenClause Chosen(Clause clause) => new(clause, Edits.Of(clause), Expansions);

    /// <summary>文節の並びに、ユーザーの操作を当てたもの。</summary>
    public IReadOnlyList<ChosenClause> ChosenClauses => [.. Clauses.Select(Chosen)];

    public ChosenClause SelectedClause => Chosen(Selected);

    public Conversion WithSelected(int selected) => this with { Edits = Edits with { Selected = selected } };

    /// <summary>clause の操作を edit にする。</summary>
    public Conversion WithEdit(Clause clause, ClauseEdit edit) => this with { Edits = Edits with { Clauses = Edits.Clauses.SetItem(clause, edit) } };

    /// <summary>文節の並びの old を replacement にし、old の操作と変換エンジンの一覧を replacement に付け替える。</summary>
    public Conversion Replace(Clause old, Clause replacement) => this with
    {
        Clauses = [.. Clauses.Select(c => ReferenceEquals(c, old) ? replacement : c)],
        Edits = Edits.Replace(old, replacement),
        Expansions = Expansions.TryGetValue(old, out var expansion) ? Expansions.Remove(old).SetItem(replacement, expansion) : Expansions,
    };
}

/// <summary>
/// 変換中のユーザーの操作。Clauses は文節ごとの選んだ候補 (文節は参照で見分ける。区切りを動かして変換し直した文節は新しい文節なので、操作は引き継がない)。
/// Resized は文節の区切りを動かしたか (届いた答えで作り直すと、ユーザーの操作が消える)。
/// </summary>
internal sealed record ConversionEdits(int Selected, bool Resized, ImmutableDictionary<Clause, ClauseEdit> Clauses)
{
    public ClauseEdit Of(Clause clause) => Clauses.TryGetValue(clause, out var edit) ? edit : ClauseEdit.None;

    /// <summary>old の操作を、old に代わる文節 replacement に付け替える (文節を書き換えずに中身を変えた新しい文節にしたとき)。</summary>
    public ConversionEdits Replace(Clause old, Clause replacement) =>
        Clauses.TryGetValue(old, out var edit) ? this with { Clauses = Clauses.Remove(old).SetItem(replacement, edit) } : this;
}

/// <summary>
/// 文節 1 つの操作。Choice は選んでいる候補 (null なら最初の候補)、Changed は候補を選び直したか (確定時に学習する)、
/// Added は一覧に無い形をキーで選んだもの (文節だけの F6〜F10・Esc のかな。一覧の最後に並べ、選び直しても消さない: ↑↓ で戻れる)。
/// </summary>
internal sealed record ClauseEdit(string? Choice, bool Changed, ImmutableList<string> Added)
{
    public static readonly ClauseEdit None = new(null, false, []);
}

/// <summary>
/// 文節と、その文節のユーザーの操作。候補の一覧・選んでいる候補は、ここから作る。
/// Expansions は変換の変換エンジンの一覧 (<see cref="Conversion.Expansions"/>)。変換の外の文節 (作っている途中) は null。
/// </summary>
internal readonly record struct ChosenClause(Clause Clause, ClauseEdit Edit, ImmutableDictionary<Clause, IReadOnlyList<string>>? Expansions = null)
{
    /// <summary>文節を選んだときに入れた変換エンジンの一覧。まだ頼んでいなければ null。</summary>
    public IReadOnlyList<string>? Expansion => Expansions?.GetValueOrDefault(Clause);

    /// <summary>候補の一覧のうち変換エンジンと文節を作るときに決まる分: <see cref="Expansion"/> (無ければ <see cref="Clause.Built"/>)。</summary>
    public IReadOnlyList<string> Listed => Expansion ?? Clause.Built;

    /// <summary>候補の一覧: <see cref="Listed"/> の後ろに、キーで選んだ一覧に無い形。</summary>
    public IReadOnlyList<string> Candidates
    {
        get
        {
            var listed = Listed;
            if (Edit.Added.Count == 0) return listed;
            var added = Edit.Added.Where(a => !listed.Contains(a)).ToList();
            return added.Count == 0 ? listed : [.. listed, .. added];
        }
    }

    public int Index
    {
        get
        {
            if (Edit.Choice is null) return 0;
            var candidates = Candidates;
            for (var i = 0; i < candidates.Count; i++)
            {
                if (candidates[i] == Edit.Choice) return i;
            }
            return -1;
        }
    }

    public string Text => Edit.Choice ?? Listed[0];

    public bool Changed => Edit.Changed;

    public string Reading => Clause.Reading;

    public bool IsEnglish => Clause.IsEnglish;

    public string? Raw => Clause.Raw;

    public string? Kana => Clause.Kana;

    public string? Engine => Clause.Engine;

    public string? ZenzaiText => Clause.ZenzaiText;

    public IReadOnlyList<CandidateNote>? Notes => Clause.Notes;

    public IReadOnlyList<string?>? Colors => Clause.Colors;

    public ImmutableHashSet<string> NotLearned => Clause.NotLearned;

    public ImmutableHashSet<string> Translations => Clause.Translations;

    public ImmutableList<(string Text, IReadOnlyList<Composition.Utility.UtilityFormat> Formats)> UtilityRankingKeys => Clause.UtilityRankingKeys;
}

/// <summary>打ちかけの読み・英字の続きの予測の候補。Key は作ったときの打ちかけ。Index は Tab で選んでいるもの (-1 なら選んでいない)。</summary>
internal sealed record PredictionList(string Key, List<Prediction> Items)
{
    public int Index { get; init; } = -1;
}

/// <summary>
/// 入力欄 1 つ分の変換ボックスの状態 (データだけ)。出来事の入口は <see cref="CompositionController"/>、
/// 場面を移す・文脈を捨てるのは <see cref="CompositionLifecycle"/>。場面と一緒に終わる値は <see cref="Scene"/> に、ほかの値はここに置く。
/// </summary>
internal sealed class CompositionState
{
    /// <summary>今の場面。移すのは <see cref="CompositionLifecycle"/> だけ。</summary>
    public CompositionScene Scene = CompositionScene.Idle.Instance;

    /// <summary>英数 (直接入力) か。入力中なら、入力が終わったときに英数に戻るか (英数で再変換した・入力中に OS が IME を閉じた・ゲームに移った)。</summary>
    public bool Direct;

    /// <summary>物理キーの層。</summary>
    public KeyLayer Keys = KeyLayer.Initial;

    /// <summary>ライブ変換の控え (<see cref="LiveConversion.LiveClauses"/>)。入力を始めるときに空にする。</summary>
    public readonly Dictionary<string, List<TypingClause.Japanese>> LiveCache = new(StringComparer.Ordinal);

    /// <summary>直前の確定。</summary>
    public LastCommit Last = LastCommit.None;
}
