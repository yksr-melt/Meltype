// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Conversion.Engines;
using Meltype.Input;

namespace Meltype.Ime;

/// <summary>
/// 入力欄 1 つ分のコア機能 (変換ボックス・入力モード・コードの行)。出来事ごとに作り、ミドルウェアの Turn に載せる。
/// Before は、出来事の始めに入力欄の事実を反映した後のキャレットの前 (コードの入力欄で届かなければ、推測した行。<see cref="CodeLines.LineBefore"/>)。
/// 状態は State に置き、このクラスは出来事の間だけ使う。
/// ここに置くのは、2 つ以上のミドルウェア (Ime/Features) が読み書きする状態と操作だけ。1 つのミドルウェアしか使わない状態はそのミドルウェアの状態にし、
/// 共有したいのがロジックだけなら純粋関数にする。このクラスはミドルウェアを呼ばない (ミドルウェアが要るものは引数で受け取る)。
/// </summary>
internal sealed class SessionCore(ImeSessionState state, ImeEnv env, string? before)
{
    public ImeSessionState State { get; } = state;

    public ImeEnv Env { get; } = env;

    public string? Before { get; } = before;

    /// <summary>入力欄のアプリの設定 (アプリ別設定を反映したもの)。</summary>
    public Settings Settings => Env.App;

    /// <summary>
    /// キーを処理するときのキャレットの前。入力欄 (State.Field。出来事に入力欄が付いていなければ前の出来事のもの) から求める。
    /// Before は出来事に付いてきた入力欄から求めるので、出来事に入力欄が付いていないときに違う。
    /// </summary>
    public string? FieldBefore => CodeLines.LineBefore(State, State.Field);

    public static SessionResult Pass => new(false, [], null);

    public static SessionResult Consumed => new(true, [], null);

    private const long UserDictionaryCheckMs = 1000;

    // ==== 変換ボックスの状態 ====

    /// <summary>英数 (直接入力) か。true の間はキーをすべてアプリに渡す (Mac の「英数」キー、「かな」キーで戻す)。</summary>
    public bool Direct => CompositionController.IsDirect(State.Composition);

    public bool DirectEnglishWord => CompositionController.InEnglishWord(State.Composition);

    /// <summary>変換ボックスに何か入っているか。</summary>
    public bool IsComposing => CompositionController.IsComposing(State.Composition);

    /// <summary>変換して候補を選んでいるか。</summary>
    public bool IsConverting => CompositionController.IsConverting(State.Composition);

    /// <summary>入力欄が確定済みの文字の削除に対応しているか (Linux の IBus では、対応していないアプリがある)。false なら確定し直さない。</summary>
    public bool CanDeleteSurrounding => State.Field?.CanRemove ?? true;

    public void SetDirect(bool direct) => CompositionController.SetDirect(State.Composition, direct);

    /// <summary>入力中に Ctrl と一緒に押すと、変換ボックスで使うキー。</summary>
    public IReadOnlyList<int> ComposingControlKeys() => CompositionController.ComposingControlKeys(State.Composition, CompositionEnvFor());

    // ==== 入力モード ====

    /// <summary>表示するモードが日本語か。コードの行で英数のまま通す位置なら英数。</summary>
    public bool ShowsJapanese() => !Direct && !CodeLines.CodeEnglishAt(State, Before, Settings);

    /// <summary>
    /// 表示するモードを japanese にする。変換中なら確定してから。日本語にするときは、コードの行もその行だけ日本語にする。
    /// 英数にするとき、toggle (日本語 ⇔ 英数の切り替え) は、日本語にしていたコードの行を英数に戻すだけで IME を開いたままにする。
    /// そうでなければ (英数キー・無変換) 直接入力にする。
    /// </summary>
    public TurnOutput Switch(bool japanese, bool toggle)
    {
        var wasJapanese = ShowsJapanese();
        var result = IsComposing ? CommitPending() : Consumed;
        if (japanese)
        {
            SetDirect(false);
            if (CodeLines.CodeEnglishAt(State, Before, Settings)) CodeLines.SetCodeLine(State, true, Before, Settings);
        }
        else
        {
            var codeLineReset = CodeLines.SetCodeLine(State, false, Before, Settings);
            if (!toggle || !codeLineReset) SetDirect(true);
        }
        return new(result, SwitchedFromJapanese: wasJapanese);
    }

    // ==== 出来事の始めと終わり ====

    /// <summary>出来事に付いてきた事実 (OS の IME の開閉・キャレットの移動・入力欄の種類) を反映する。</summary>
    public static void ApplyFacts(ImeSessionState state, ImeEvent e, Settings settings)
    {
        // OS の IME の開閉が変わった (アプリ・Windows が変えた・ほかのフロントの操作): 本体のモードを合わせる
        if (e.ImeOpen is { } open && CompositionController.IsDirect(state.Composition) == open)
        {
            CompositionController.SetDirect(state.Composition, !open);
            CompositionController.ForgetDirectInput(state.Composition);
        }
        if (e is ImeEvent.WithCaret { Caret: var caret })
        {
            if (caret.Moved)
            {
                CompositionController.ForgetLastCommit(state.Composition);
                // PassedChar は語の続きの打鍵: Meltype キーボードはアプリが文字を入れる前に、Meltype IME はキャレット直前の文字の更新を確かめてから付ける。
                if (CompositionController.InEnglishWord(state.Composition) &&
                    caret is { FocusLeft: false, FocusEntered: false, Ctrl: false, PassedKey: > 0, PassedChar: var passedChar } &&
                    ImeStates.EnglishWordCharacters.Contains((char)passedChar))
                    CompositionController.KeepEnglishWord(state.Composition);
                else
                    CompositionController.ForgetDirectInput(state.Composition);
            }
            if (caret.PassedKey is { } vk) CodeLines.CaretMoved(state, vk, caret.Ctrl);
            // 入力欄を出入りした (入った知らせだけで、出た知らせが来ないこともある)
            if (caret.FocusLeft || caret.FocusEntered) CodeLines.ForgetCodeLine(state);
        }
        if (e.Field is not { } field) return;
        // エディターとターミナルを行き来した (VS Code など、同じ入力欄の本体のまま)・コードの入力欄でなくなった: 日本語にしていたら英数に戻す
        if (CodeLines.CodeFocusOf(field, settings) is { } focus)
            state.Code = focus == CodeFocus.None ? null : state.Code is { } code && code.Terminal == (focus == CodeFocus.Terminal) ? code : new CodeField(focus == CodeFocus.Terminal);
        // コードの入力欄でキャレットの前を読めないと、コードの行として英数にする。読めない入力欄を調べられるように、変わったときだけ書く
        var unreadable = CodeLines.CodeInput(state) && field.Before is null;
        if (unreadable != state.UnreadableCode)
        {
            state.UnreadableCode = unreadable;
            Diagnostics.Log.Decision(unreadable
                ? $"コードの入力欄で、キャレットの前の文字が届かないので、コードの行として英数にします (アプリ: {field.App ?? "不明"})"
                : "コードの入力欄で、キャレットの前の文字が届くようになりました");
        }
    }

    /// <summary>最後のミドルウェア。出来事の種類ごとに変換ボックスを呼ぶ。view が null だと、フロントは変換中の表示を消すので、表示を変えない出来事は今の表示を返す。</summary>
    public static TurnOutput Dispatch(Turn<SessionCore> turn)
    {
        var core = turn.Core;
        var active = turn.Active;
        var e = turn.Event;
        return e.Match(new ImeEvent.Cases<TurnOutput>
        {
            KeyPressed = _ => active && turn.Key is { } key ? core.ComposeKey(key, e.Field) : core.Leave(),
            KeyReleased = released => !active ? core.Unchanged() : core.HandleKeyUp(ToggleShortcut.NormalizeKey(released.Key.Vk), released.Key.Physical),
            ModeToggleRequested = _ => active ? core.Switch(!core.ShowsJapanese(), toggle: true) : core.Unchanged(),
            JapaneseModeSelected = _ => active ? core.Switch(true, toggle: false) : core.Unchanged(),
            AlphanumericModeSelected = _ => active ? core.Switch(false, toggle: false) : core.Unchanged(),
            CommitRequested = _ => core.CommitPending(),
            CommittedByApp = _ => core.CommittedOutside(),
            // 番号は前の応答の一覧 (変換の候補か、予測変換の候補とその後ろに並べた入力中の文節の候補か) で読む
            CandidateClicked = clicked => clicked.CommitThroughClause && !active ? core.Unchanged()
                : core.State.ListedPredictions ? core.SelectPrediction(clicked.Index)
                : core.SelectCandidate(clicked.Index, clicked.CommitThroughClause),
            CandidateHighlighted = highlighted => core.State.ListedPredictions ? core.Unchanged() : core.SelectCandidate(highlighted.Index),
            ConversionFinished = _ => active && core.RefreshConversion() is { } refreshed ? refreshed : core.Unchanged(),
            CaretMoved = _ => core.Unchanged(),
            StateRequested = _ => core.Unchanged(),
            InstanceDestroyed = _ => core.Unchanged(),
        });
    }

    /// <summary>出来事を処理した後にフロントに返す状態。</summary>
    public ImeState StateAfter(ImeEvent e, bool active, TurnOutput output, long rev)
    {
        var settings = Settings;
        var result = output.Result;
        // キーでアプリの文字が変わったあとの位置は、フロントが次の出来事 (caret) で知らせる
        var japanese = ShowsJapanese();
        // 入力モードを明示的に切り替えて、表示するモードが変わったか
        var switched = output.SwitchedFromJapanese is { } wasJapanese && japanese != wasJapanese;
        State.ListedPredictions = result.View is { } shown && SessionResult.ListsPredictions(shown) == true;
        var indicate = switched && settings.EffectiveModeIndicator != ModeIndicatorTiming.Never ||
            ImeFields.AnnouncesFocus(e) && settings.EffectiveModeIndicator == ModeIndicatorTiming.OnSwitchAndFocus;
        return new ImeState
        {
            HandlesInput = active,
            ImeOpen = !Direct,
            LanguageMode = active && japanese ? ImeLanguageMode.Japanese : ImeLanguageMode.Alphanumeric,
            ModeIndicatorMs = active && indicate && result.View is null ? ImeStates.ModeIndicatorMs : 0,
            Capture = ImeStates.Capture(active, Direct, japanese, DirectEnglishWord, settings, ImeFields.IsGame(State.Field), ComposingControlKeys(), output.CapturedKeys),
            Revision = rev,
        };
    }

    // ==== 変換ボックスの操作 ====

    /// <summary>
    /// キーを 1 つ処理する。入力モードを切り替えるキーの意味は ModeKeys が決めるので、ここでは見ない。
    /// </summary>
    /// <param name="position">押したキーの位置 (<see cref="KeyPress.Position"/>)。</param>
    /// <param name="releaseFollows">ワークアラウンド (ImeEvent.KeyReleased): 離したことは <see cref="HandleKeyUp"/> で届く。false なら押した直後に離したとみなす。</param>
    /// <param name="slashAtStart">打ち始めの / を中黒 (・) にするか (SigilWords)。</param>
    public SessionResult ComposeKey(int vk, int position, char? ch, bool shift, bool control, bool alt, bool command,
        bool releaseFollows = false, ImeField? keyField = null, char? passedChar = null, bool slashAtStart = false)
    {
        var settings = Settings;
        LeaveEnglishWordAt(ch);
        var now = Env.NowMs;
        if (Direct && (!settings.DirectModeAutoDetect || DirectEnglishWord) || !settings.Enabled)
            return Call(CompositionEnvFor(), c => CompositionController.Pass(State.Composition, c, now));
        RefreshUserDictionary(now);
        var result = Call(CompositionEnvFor(keyField) with { SlashAtStart = slashAtStart }, c => CompositionController.Press(State.Composition, c, new KeyPress(vk, position, ch, shift, control, alt, command, now) { PassedChar = passedChar }, releaseFollows));
        // アプリに渡したキー (変換していないときの BackSpace・矢印・Enter など) はキャレットを動かすかもしれない。
        // 前に確定した語を確定し直さない (消す位置がずれて関係ない文字を消さないように)
        if (!result.Consumed && !IsComposing) ForgetLastCommit();
        return result;
    }

    /// <summary>押したキー (<see cref="SessionKey"/>) を 1 つ処理する。</summary>
    public SessionResult ComposeKey(SessionKey key, ImeField? keyField, bool slashAtStart = false) =>
        ComposeKey(key.Vk, key.Position, key.Ch, key.Key.Shift, key.Key.Ctrl, key.Key.Alt, key.Key.Command, key.Key.ReleaseFollows, keyField,
            key.OriginalCh > 0 ? (char)key.OriginalCh : null, slashAtStart);

    /// <summary>英数で英語と判定した語の続きを打っているとき、ch かキャレットの前の最後の文字が語の続きを終える文字なら、語の続きをやめる。</summary>
    public void LeaveEnglishWordAt(char? ch)
    {
        if (DirectEnglishWord && (EndsEnglishWord(ch) || FieldBefore is [.., var last] && EndsEnglishWord(last))) CompositionController.LeaveEnglishWord(State.Composition);
    }

    /// <summary>英数で英語と判定した語の続きを終える文字 (英数字・@・_ でない文字)。</summary>
    private static bool EndsEnglishWord(char? c) => c is { } ch && !char.IsAsciiLetterOrDigit(ch) && ch is not ('@' or '_');

    /// <summary>
    /// 変換・無変換・ひらがな/カタカナ キー。設定「入力中のキーの役割を分ける」が ON (無変換は「無変換でカタカナを切り替える」が ON でもよい) で入力中なら、変換ボックスで処理する (issue #199)。
    /// そうでなければ null (入力モードの切り替えに使う)。
    /// </summary>
    public SessionResult? HandleRoleKey(int vk)
    {
        if (vk is not (VirtualKeys.Convert or VirtualKeys.NonConvert or VirtualKeys.Kana)) return null;
        // 無変換でのカタカナ切り替えは、役割を分ける設定が OFF でも働く (CompositionController 側で NonConvertCyclesKana を見る)
        var settings = Settings;
        if (State.Composition.Scene is not CompositionScene.WithInput input || Direct) return null;
        if (!(settings.SeparateKeyRoles || vk == VirtualKeys.NonConvert && CompositionLifecycle.NonConvertCyclesKana(input, settings))) return null;
        return ComposeKey(vk, vk, null, false, false, false, false);
    }

    /// <summary>
    /// ワークアラウンド (ImeEvent.KeyReleased): releaseFollows を付けて押したキーを離した。親指シフトの親指キー・中指NICOLA のシフトのキーを離したことを、
    /// かな配列に伝える (文字に使わずに離した親指キーは、もとの変換・無変換をする)。
    /// 本体が受け持っている間に Consumed が false なら、保留していた押下と解放をアプリに渡す。
    /// </summary>
    public SessionResult HandleKeyUp(int vk, PhysicalKey? physical) =>
        Call(CompositionEnvFor(), c => CompositionController.Release(State.Composition, c, vk, InputModes.Position(vk, physical)));

    /// <summary>フォーカスが外れたときなど。未確定の内容をそのまま確定する。</summary>
    public SessionResult CommitPending()
    {
        var result = Call(CompositionEnvFor(), c => CompositionController.CommitPending(State.Composition, c));
        CompositionController.ResetContext(State.Composition);
        return result;
    }

    /// <summary>OS が変換中の文字を表示のまま確定した: 本体も確定したことにする。文字はもう入っているので、確定し直しも入れない。</summary>
    public SessionResult CommittedOutside()
    {
        Call(CompositionEnvFor() with { CanDeleteBackward = false }, c => CompositionController.CommitPending(State.Composition, c));
        CompositionController.ResetContext(State.Composition);
        return Consumed;
    }

    /// <summary>受け持たなくなった (一時停止・動作モードの変更): 変換中の内容は確定して、キーはアプリに通す。</summary>
    public SessionResult Leave() => IsComposing ? CommitPending() with { Consumed = false } : Pass;

    /// <summary>パスワード欄に移ったとき、未確定入力と前の欄の文脈を確定せずに捨てる。</summary>
    public void CancelPending()
    {
        CompositionController.CancelPending(State.Composition);
        State.ShownView = null;
        State.Code = null;
    }

    /// <summary>
    /// このセッションの外でキャレットが動いた (OS の IME がアプリに通したキー・クリック・別の入力欄に移った) とき。
    /// 前に確定した語を、次の語の文脈で確定し直さないようにする。
    /// </summary>
    public void ForgetLastCommit() => CompositionController.ForgetLastCommit(State.Composition);

    /// <summary>
    /// 文字を伴わない・扱えないキーを、変換ボックスの状態を変えずにアプリへそのまま渡す (Consumed = false)。
    /// 不正な C ABI の引数で不正な文字列を作らないための経路。
    /// </summary>
    public SessionResult PassThrough() => Call(CompositionEnvFor(), c => CompositionController.Pass(State.Composition, c, Env.NowMs));

    /// <summary>
    /// 未確定の内容を確定したうえで、元の OS イベントを 1 回だけアプリへ通す (Consumed = false)。
    /// 補助面の文字 (非 BMP) を char へ切り詰めずに渡すための経路。確定と pass-through を二重に行わない。
    /// </summary>
    public SessionResult CommitForPassThrough() => CommitForPassThrough(preserveLatinRaw: false, preserveText: false);

    /// <summary>
    /// 結合文字が直前の文字に付くよう、確定する文字列に自動空白を加えない。
    /// 結合アクセントなら、明示的に選択していない ASCII 英字の原文を優先して確定する。
    /// </summary>
    public SessionResult CommitCombiningForPassThrough(bool preserveLatinRaw) => CommitForPassThrough(preserveLatinRaw, preserveText: true);

    private SessionResult CommitForPassThrough(bool preserveLatinRaw, bool preserveText)
    {
        var result = Call(CompositionEnvFor(), c => CompositionController.CommitPending(State.Composition, c, consumed: false, preserveLatinRaw, preserveText));
        CompositionController.ResetContext(State.Composition);
        return result;
    }

    /// <summary>入力の内容を変えない出来事 (フォーカス・キャレットの知らせなど) の結果。表示は今のまま (変換中ならその表示)。</summary>
    public SessionResult Unchanged() => Call(CompositionEnvFor(), c => CompositionController.Current(State.Composition, c));

    /// <summary>背景の変換の結果が届いたとき (変換エンジンの ResultReady を入力スレッドに移して呼ぶ)。表示が変わらないなら null (入力していない・候補を開いている)。</summary>
    public SessionResult? RefreshConversion() => Call(CompositionEnvFor(), c => CompositionController.RefreshConversion(State.Composition, c));

    /// <summary>候補ウィンドウで候補をクリックしたとき。</summary>
    public SessionResult SelectCandidate(int index, bool commitThroughClause = false) =>
        Call(CompositionEnvFor(), c => CompositionController.SelectCandidate(State.Composition, c, index, commitThroughClause));

    /// <summary>候補の一覧で予測変換の候補をクリックしたとき。その候補を確定する。後ろに並べた入力中の文節の候補なら、その文節までを確定する。</summary>
    public SessionResult SelectPrediction(int index) => Call(CompositionEnvFor(), c => CompositionController.CommitPredictionAt(State.Composition, c, index));

    /// <summary>入力欄を作り直さないフロント (Meltype キーボード) でも、外で変えたユーザー辞書を使う。</summary>
    private void RefreshUserDictionary(long now)
    {
        if (IsComposing || now - State.UserDictionaryCheckedMs < UserDictionaryCheckMs) return;
        State.UserDictionaryCheckedMs = now;
        Env.UserDictionary?.Refresh();
    }

    /// <summary>変換ボックスを呼び、出した表示を覚える (表示を作り直さない出来事は、この表示を返す)。</summary>
    private T Call<T>(CompositionEnv composition, Func<CompositionEnv, T> run)
    {
        var result = run(composition);
        if (composition.Output.View is { } shown) State.ShownView = shown.View;
        return result;
    }

    /// <summary>変換ボックスの処理に渡す、今の設定と入力欄の状態。</summary>
    private CompositionEnv CompositionEnvFor(ImeField? keyField = null)
    {
        var (state, env, settings) = (State, Env, Settings);
        var lateResults = env.Parts.LateResults();
        var before = CodeLines.LineBefore(state, state.Field);
        CompositionEnv composition = null!;
        composition = new(env.Parts.Detector, env.Parts.Conversion, settings.LearningEnabled ? env.Parts.Services : env.Parts.Services.WithoutLearning(), settings)
        {
            ReadingOf = env.Parts.ReadingOf,
            PrivateField = ImeFields.ForbidsLearning(state.Field),
            ClassifyDirect = env.Parts.ClassifyDirect is { } classify ? (letters, final) => classify(letters, final, settings) : null,
            Selection = state.Field?.Selection,
            CanDeleteBackward = CanDeleteSurrounding,
            Clipboard = () => env.Environment.ClipboardText,
            OtherTipVersion = () => env.Environment.OtherTipVersion,
            NowPlaying = env.Parts.NowPlaying,
            Corrected = env.Parts.Corrected,
            Before = before,
            EditableBefore = keyField is { CanRemove: true, Composing: false, Selection: null or "" } field ? field.Before : null,
            After = state.Field?.After,
            LateResults = lateResults,
            ShowTypingCandidates = state.Field?.ShowTypingCandidates == true,
            Deadline = lateResults ? Deadline.Expired : Deadline.Unbounded,
            Time = env.Parts.Time,
            Shown = state.ShownView,
            Context = () => CompositionContext.ContextOf(state.Composition, composition),
        };
        return composition;
    }
}
