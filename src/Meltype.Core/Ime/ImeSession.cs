// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;
using Meltype.Input;
using Meltype.Learning;

namespace Meltype.Ime;

/// <summary>
/// 1 つの入力欄。入力モード (日本語 / 英数・コードの行) とモードを切り替えるキーの意味は、どの OS のフロントでもここで決める。
///   設定「入力モード切り替えキー」: 日本語 ⇔ 英数。入力中は変換ボックスの英字表示の切り替え、変換中は変換ボックスのキー (Shift+Space は「前の候補へ」)
///   半角/全角 (切り替えキーに無いとき): 何もしない (アプリに通すと PowerShell (PSReadLine) が @ として入れる)
///   英数: 英数にする (変換中なら確定してから)
///   かな (ひらがな/カタカナ): 日本語にする
///   変換・無変換: 変換していないときに日本語 / 英数にする。日本語で文字を選んでいれば、変換は選んだ文字の再変換。親指シフトの配列では親指キー
///   左右の Alt の単独押し: 設定「左 Alt で英数 / 右 Alt で日本語」が ON なら、英数 / 日本語にする
///   かな・変換・無変換は、設定「入力中のキーの役割を分ける」が ON で変換中なら、変換ボックスで使う
/// 日本語 ⇔ 英数の切り替えは、表示しているモードを入れ替える。コードの行 (英数のまま通る所) で日本語にすると、その行を日本語にする。
/// 入力欄の事実 (アプリ・性質) は、出来事に付いてきた最後のものを使う。
/// </summary>
internal static class ImeSession
{
    /// <summary>入力欄 1 つ分の状態を作る。</summary>
    public static ImeSessionState Create(ImeEnv env)
    {
        env.UserDictionary?.Refresh();
        var state = new ImeSessionState { UserDictionaryCheckedMs = env.TimeMs() };
        return state;
    }

    public static void Close(ImeSessionState state, ImeEnv env, ImeField? field = null)
    {
        field ??= state.Field;
        if (!IsComposing(state) || ImeFields.IsPassword(field)) return;
        state.Field = field;
        if (ImeFields.ForbidsLearning(field)) CompositionController.MarkPrivate(state.Composition);
        CommitPending(state, ForField(state, env));
    }

    /// <summary>
    /// パスワード欄か。
    /// ワークアラウンド: ターミナルの sudo・ssh は、パスワードを尋ねていることを OS に知らせない (エコーを止めるだけ) ので、
    /// キャレットの前の行がパスワードのプロンプトならパスワード欄とする (#1201)。
    /// </summary>
    private static bool IsPassword(ImeField? field) =>
        field is not null && (field.Traits.Contains(ImeTrait.Password) ||
            field.Before is { } before && IsTerminal(field) && LineContext.IsPasswordPrompt(before));

    /// <summary>
    /// ターミナルか。ImeTrait.Terminal は IBus・fcitx5・meltype-tty しか送らないので、Windows・macOS のためにアプリ・要素の名前でも見る。
    /// アプリ別設定の種類は見ない (種類を「一般」にしたターミナルでも、パスワードは日本語にしない)。
    /// </summary>
    private static bool IsTerminal(ImeField field) =>
        field.Traits.Contains(ImeTrait.Terminal) || field.App is { } app && LineContext.ClassifyFocus(app, field.Element) == CodeFocus.Terminal;

    private static bool ForbidsLearning(ImeField? field) => IsPassword(field) || field?.Traits.Contains(ImeTrait.Private) == true;

    /// <summary>
    /// この入力欄で入力を受け持つか。設定「動作モード」がこのフロントの入力方式で、一時停止中・アプリ別設定で OFF・ゲーム (Meltype キーボード)・パスワード欄・
    /// 日本語以外の入力言語 (設定)・メールアドレスと数字の入力欄・フロントが文字を送れない所・入力欄でない所 (アプリ別設定で「入力欄とみなす」アプリとターミナルを除く) でない。
    /// </summary>
    public static bool IsActive(IImeEnvironment environment, Settings settings, ImeField? field)
    {
        var traits = field?.Traits ?? [];
        var app = field?.App;
        return (environment.InputMethod is not { } method || settings.Mode == method) && settings.Enabled &&
            !IsPassword(field) && !traits.Contains(ImeTrait.Email) && !traits.Contains(ImeTrait.Numeric) && !traits.Contains(ImeTrait.Unreachable) &&
            !(settings.JapaneseKeyboardOnly && traits.Contains(ImeTrait.OtherLanguage)) &&
            !(traits.Contains(ImeTrait.NonText) && !IsGameChat(settings, field) && !settings.TreatsAsTextInput(app) && !(app is not null && LineContext.TerminalProcesses.Contains(app))) &&
            settings.IsAppEnabled(app) && !(environment.InputMethod == InputMode.Keyboard && IsGame(settings, field));
    }

    /// <summary>
    /// ゲームで、チャット欄が開いていないか。Meltype キーボードはゲームでは止める (チャット欄が開いている間 (IsGameChat) だけ受け持つ)。
    /// Meltype IME・macOS・Linux のフロントは OS の IME そのものなので、止めるとチャットで日本語を打てなくなる (#1805)。
    /// 受け持ったまま英数で始め、英数ではキーを横取りしない (自動判定もしない) ので、操作のキーはそのままゲームに届く。
    /// </summary>
    public static bool IsGame(Settings settings, ImeField? field) => IsGameApp(settings, field) && !IsGameChat(settings, field);

    /// <summary>ゲームで、チャット欄が開いている (ImeTrait.ImeContext)。Meltype IME・macOS・Linux のフロントは ImeContext を送らないので、false。</summary>
    public static bool IsGameChat(Settings settings, ImeField? field) =>
        IsGameApp(settings, field) && field?.Traits.Contains(ImeTrait.ImeContext) == true;

    private static bool IsGameApp(Settings settings, ImeField? field) =>
        settings.IsGame(field?.App, field?.Traits.Contains(ImeTrait.Game) == true);

    public static ImeOutput Handle(ImeSessionState state, ImeEnv env, ImeEvent e, long rev)
    {
        var field = e.Field ?? state.Field;
        if (ImeFields.ForbidsLearning(field)) CompositionController.MarkPrivate(state.Composition);
        if (ImeFields.IsPassword(field)) return HandlePassword(state, env, e, rev);
        state.Field = field;
        env = ForField(state, env);
        var settings = env.App;
        var active = ImeFields.IsActive(env.Environment, env.Settings, state.Field);
        var lastSnippet = state.LastSnippet;
        if (e is ImeEvent.KeyPressed or ImeEvent.WithCaret { Caret.Moved: true }) state.LastSnippet = null;
        AltKeys.NoteAltInterruption(state, e);
        ApplyFacts(state, e, settings);
        var game = ApplyGame(state, env.Settings);
        var before = CodeLines.LineBefore(state, e.Field);
        var (fieldModes, fieldKey) = InputModes.FieldModeOf(env, state.Field);
        if (e is ImeEvent.WithCaret { Caret.FocusEntered: true }) InputModes.EnterField(state, env, active && !game, before);
        var wasJapanese = InputModes.ShowsJapanese(state, before, settings);
        var composing = IsComposing(state);
        var handled = Dispatch(state, env, e, active, wasJapanese, before, lastSnippet);
        var result = WithPaste(state, Verify(state, handled.Result, e.Field), settings);
        // ゲームでは、Enter で確定・Esc で取り消したら英数に戻す。ゲーム (Minecraft 26.2 までの GLFW など) はチャットを閉じたことを知らせてこないので、
        // 日本語のままだと閉じたあとの移動のキー (WASD) が変換中の文字になる。チャットを送る・閉じる前の Enter・Esc を区切りにする
        if (game && composing && !IsComposing(state) && e is ImeEvent.KeyPressed { Key.Vk: VirtualKeys.Return or VirtualKeys.Escape }) CompositionController.SetDirect(state.Composition, true);
        CodeLines.TrackLine(state, e, result);
        InputModes.RememberFieldMode(state, e, result, handled.ExplicitChange, wasJapanese, InputModes.ShowsJapanese(state, before, settings), fieldModes, fieldKey);
        return new(StateAfter(state, env, e, active, game, handled.ExplicitChange && InputModes.ShowsJapanese(state, before, settings) != wasJapanese, before, result, rev), result);
    }

    /// <summary>パスワード欄に入った・パスワード欄の出来事。受け持たずに、前の入力と入力欄の中身を捨てる。</summary>
    private static ImeOutput HandlePassword(ImeSessionState state, ImeEnv env, ImeEvent e, long rev)
    {
        if (!ImeFields.IsPassword(state.Field))
        {
            CancelPending(state);
            state.LastSnippet = null;
            state.ListedPredictions = false;
            state.AltDown = 0;
            state.AltNotAlone = null;
            state.UnreadableCode = false;
            state.Line.Clear();
            // 秘密欄の周辺文字列や選択範囲をセッションに残さない。
            state.Field = new ImeField { Traits = [ImeTrait.Password] };
        }
        if (e.ImeOpen is { } open) CompositionController.SetDirect(state.Composition, !open);
        return new(ImeStates.InitialState(false, !Direct(state), ForField(state, env).App, game: false, entered: false, rev), Pass);
    }

    /// <summary>ゲームか (<see cref="ImeFields.IsGame"/>)。ゲームに入ったら英数にし、チャット欄を開いたら日本語にする (閉じたら英数に戻すのは <see cref="Handle"/>)。</summary>
    private static bool ApplyGame(ImeSessionState state, Settings all)
    {
        var game = ImeFields.IsGame(all, state.Field);
        if (game && !state.Game) CompositionController.SetDirect(state.Composition, true);
        else if (state.Game && ImeFields.IsGameChat(all, state.Field)) CompositionController.SetDirect(state.Composition, false);
        state.Game = game;
        return game;
    }

    /// <summary>出来事の種類ごとの処理。view が null だと、フロントは変換中の表示を消すので、表示を変えない出来事は今の表示を返す。</summary>
    private static Handled Dispatch(ImeSessionState state, ImeEnv env, ImeEvent e, bool active, bool wasJapanese, string? before, (string Text, string Typed)? lastSnippet) =>
        e.Match(new ImeEvent.Cases<Handled>
        {
            KeyPressed = pressed => active ? HandleKey(state, env, pressed.Key, e.Field, before, env.App, lastSnippet) : Leave(state, env),
            KeyReleased = released => !active ? Unchanged(state, env)
                : released.Key.Vk is VirtualKeys.LMenu or VirtualKeys.RMenu ? AltKeys.AltReleased(state, env, released.Key, before, env.App)
                : HandleKeyUp(state, env, ToggleShortcut.NormalizeKey(released.Key.Vk), released.Key.Physical),
            ModeToggleRequested = _ => active ? InputModes.Switch(state, env, !wasJapanese, before, toggle: true) : Unchanged(state, env),
            JapaneseModeSelected = _ => active ? InputModes.Switch(state, env, true, before, toggle: false) : Unchanged(state, env),
            AlphanumericModeSelected = _ => active ? InputModes.Switch(state, env, false, before, toggle: false) : Unchanged(state, env),
            CommitRequested = _ => CommitPending(state, env),
            CommittedByApp = _ => CommittedOutside(state, env),
            // 番号は前の応答の一覧 (変換の候補か、予測変換の候補とその後ろに並べた入力中の文節の候補か) で読む
            CandidateClicked = clicked => clicked.CommitThroughClause && !active ? Unchanged(state, env)
                : state.ListedPredictions ? SelectPrediction(state, env, clicked.Index)
                : SelectCandidate(state, env, clicked.Index, clicked.CommitThroughClause),
            CandidateHighlighted = highlighted => state.ListedPredictions ? Unchanged(state, env) : SelectCandidate(state, env, highlighted.Index),
            ConversionFinished = _ => active && RefreshConversion(state, env) is { } refreshed ? refreshed : Unchanged(state, env),
            CaretMoved = _ => Unchanged(state, env),
            StateRequested = _ => Unchanged(state, env),
            InstanceDestroyed = _ => Unchanged(state, env),
        });

    /// <summary>出来事を処理した後にフロントに返す状態。switched は、入力モードを明示的に切り替えて表示するモードが変わったか。</summary>
    private static ImeState StateAfter(ImeSessionState state, ImeEnv env, ImeEvent e, bool active, bool game, bool switched, string? before, SessionResult result, long rev)
    {
        var settings = env.App;
        var snippetKeys = SnippetInput.CapturedKeys(state, env, e, result, settings);
        // キーでアプリの文字が変わったあとの位置は、フロントが次の出来事 (caret) で知らせる
        var japanese = InputModes.ShowsJapanese(state, before, settings);
        state.ListedPredictions = result.View is { } shown && SessionResult.ListsPredictions(shown) == true;
        var indicate = switched && settings.EffectiveModeIndicator != ModeIndicatorTiming.Never ||
            ImeFields.AnnouncesFocus(e) && settings.EffectiveModeIndicator == ModeIndicatorTiming.OnSwitchAndFocus;
        return new ImeState
        {
            HandlesInput = active,
            ImeOpen = !Direct(state),
            LanguageMode = active && japanese ? ImeLanguageMode.Japanese : ImeLanguageMode.Alphanumeric,
            ModeIndicatorMs = active && indicate && result.View is null ? ImeStates.ModeIndicatorMs : 0,
            Capture = ImeStates.Capture(active, Direct(state), japanese, DirectEnglishWord(state), settings, game, ComposingControlKeys(state, env), snippetKeys),
            Revision = rev,
        };
    }

    private static void ApplyFacts(ImeSessionState state, ImeEvent e, Settings settings)
    {
        // OS の IME の開閉が変わった (アプリ・Windows が変えた・ほかのフロントの操作): 本体のモードを合わせる
        if (e.ImeOpen is { } open && Direct(state) == open)
        {
            CompositionController.SetDirect(state.Composition, !open);
            ForgetDirectInput(state);
        }
        if (e is ImeEvent.WithCaret { Caret: var caret })
        {
            if (caret.Moved)
            {
                ForgetLastCommit(state);
                // PassedChar は語の続きの打鍵: Meltype キーボードはアプリが文字を入れる前に、Meltype IME はキャレット直前の文字の更新を確かめてから付ける。
                if (DirectEnglishWord(state) &&
                    caret is { FocusLeft: false, FocusEntered: false, Ctrl: false, PassedKey: > 0, PassedChar: var passedChar } &&
                    ImeStates.EnglishWordCharacters.Contains((char)passedChar))
                    CompositionController.KeepEnglishWord(state.Composition);
                else
                    ForgetDirectInput(state);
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

    /// <summary>
    /// フロントは CapsLock を反映した文字を送る。設定が OFF なら、CapsLock が ON の英字の大小を Shift の側にそろえる
    /// (CapsLock を ON のままでも日本語に変換したい人と、日本語入力中も CapsLock で大文字を打ちたい人がいる)。
    /// </summary>
    private static ImeKey CapsLockApplied(ImeKey key, Settings settings)
    {
        if (!key.CapsLock || settings.CapsLockTypesCapitals || key.Ch is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z')) return key;
        var c = (char)key.Ch;
        return key with { Ch = key.Shift ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c) };
    }

    private static Handled HandleKey(ImeSessionState state, ImeEnv env, ImeKey key, ImeField? field, string? before, Settings settings, (string Text, string Typed)? lastSnippet)
    {
        var originalCh = key.Ch;
        key = CapsLockApplied(key, settings);
        var vk = key.Vk != 0 ? ToggleShortcut.NormalizeKey(key.Vk) : VirtualKeyOf(key.Ch);
        // 左右の Alt の押下は、単独押しかを見分けるためだけに受け取る (変換中の文字はそのまま。アプリに通す)
        if (vk is VirtualKeys.LMenu or VirtualKeys.RMenu)
        {
            AltKeys.AltPressed(state, key, vk);
            return PassThrough(state, env);
        }
        if (InputModes.HandleKey(state, env, key, vk, field, before) is { } mode) return mode;
        if (!IsComposing(state) && !key.Ctrl && !key.Alt && !key.Command && SnippetInput.Snippet(state, env, vk, key, field?.Before, settings, lastSnippet) is { } snippet) return snippet;
        if (PassesCharacter(state, env, key) is { } passed) return passed;
        var result = ComposeKey(state, env, vk, KeyPosition(vk, key, settings), key.Ch > 0 ? (char)key.Ch : null, key.Shift, key.Ctrl, key.Alt, key.Command, key.ReleaseFollows, keyField: field,
            passedChar: originalCh > 0 ? (char)originalCh : null);
        // 修飾キーの押下だけではキャレットは動かない。
        if (!result.Consumed && !VirtualKeys.IsModifier(vk)) CodeLines.CaretMoved(state, vk, key.Ctrl);
        return result;
    }

    /// <summary>変換ボックスに入れずに、未確定の内容を確定してからアプリに通す文字 (複数のスカラーの文字・結合文字・補助面の文字) と不正な文字。ほかの文字なら null。</summary>
    private static SessionResult? PassesCharacter(ImeSessionState state, ImeEnv env, ImeKey key)
    {
        // 複数のスカラーの文字 (アプリが元のイベントで入れる): 先頭が結合文字なら直前の文字につなげて確定する
        if (key.Text is { Length: > 0 } text && Rune.DecodeFromUtf16(text, out var first, out _) == System.Buffers.OperationStatus.Done)
        {
            return IsCombining(first)
                ? CommitCombiningForPassThrough(state, env, preserveLatinRaw: first.Value is >= 0x0300 and <= 0x036F)
                : CommitForPassThrough(state, env);
        }
        // 不正な Unicode (負数・単独サロゲート・上限超過) は、状態を変えずにアプリへそのまま渡す
        if (key.Ch != 0 && !Rune.IsValid(key.Ch)) return PassThrough(state, env);
        // 結合文字は、未確定の表示に取り込まず、直前の内容を確定してからアプリに通す。
        // U+0300..036F の Latin アクセントのみ ASCII 英字の原文を優先する (濁点・異体字セレクターでは、日本語の表示や選んだ候補をそのまま確定する)
        if (key.Ch != 0 && IsCombining(new Rune(key.Ch))) return CommitCombiningForPassThrough(state, env, preserveLatinRaw: key.Ch is >= 0x0300 and <= 0x036F);
        // 補助面の文字 (絵文字など) は char に入らないので、未確定の内容を確定してからアプリに通す
        return key.Ch >= 0x10000 ? CommitForPassThrough(state, env) : null;
    }

    private static bool IsCombining(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>かな配列で使う、押したキーの位置 (<see cref="Position"/>)。</summary>
    private static int KeyPosition(int vk, ImeKey key, Settings settings)
    {
        var position = Position(vk, key.Physical);
        if (settings.InputStyle != InputStyle.Kana || settings.KanaLayout != KanaLayout.Jis) return position;
        // US 配列のバッククォートはかな配列の位置にだけ対応づける。ショートカット用の仮想キーは変えない。
        if (key.Ch is '`' or '~' && (key.Physical?.IsGravePosition == true || key.Physical is null && key.Vk == 0)) return 0xE2;
        // US 配列の Shift+- は _。JIS かなでは、US 配列にない ¥ キーの長音をこの位置で打てるようにする。
        return position == VirtualKeys.OemMinus && key.Shift && key.Ch == '_' ? 0xDC : position;
    }

    /// <summary>文字を入力するキーの仮想キーコード。特別な扱いのない文字 (記号など) は 0x07 (本体は文字だけを見る)。</summary>
    internal static int VirtualKeyOf(int ch) => ch switch
    {
        >= 'a' and <= 'z' => ch - 0x20,
        >= 'A' and <= 'Z' or >= '0' and <= '9' or ' ' => ch,
        ',' => VirtualKeys.OemComma,
        '.' => VirtualKeys.OemPeriod,
        '-' => VirtualKeys.OemMinus,
        '/' => VirtualKeys.Oem2,
        '[' => 0xDB,
        ']' => 0xDD,
        _ => 0x07,
    };

    /// <summary>
    /// 確定し直し (DeleteBefore) を、フロントが渡したキャレットの前の文字と照合する。消す文字 (Expect) がキャレットの前に無い・
    /// キャレットの前が分からない・消せない入力欄・変換中の文字の外を書き換える (今の語が無い) ときは、前の文字を消さずに今の語 (Current。無ければ Text) だけを入れる。
    /// </summary>
    private static SessionResult Verify(ImeSessionState state, SessionResult result, ImeField? field)
    {
        if (!result.Commits.Any(edit => edit.DeleteBefore > 0)) return result;
        var before = field?.Before;
        var edits = new List<TextEdit>(result.Commits.Count);
        foreach (var edit in result.Commits)
        {
            var verified = edit.DeleteBefore == 0 ||
                before is not null && edit.Expect is { } expect && expect.Length == edit.DeleteBefore && before.EndsWith(expect, StringComparison.Ordinal) &&
                CanDeleteSurrounding(state) && !(field?.Composing == true && edit.Current is null);
            var applied = verified ? edit : edit with { DeleteBefore = 0, Text = edit.Current ?? edit.Text, Expect = null, Current = null };
            if (!verified) Diagnostics.Log.Decision("確定し直す文字がキャレットの前に無いので、前の文字を消しません");
            before = before is null ? null : before[..^applied.DeleteBefore] + applied.Text;
            edits.Add(applied);
        }
        return result with { Commits = edits };
    }

    /// <summary>
    /// キーを送って文字を入れるフロント (Meltype キーボード) が貼り付けで入れる確定: アプリ別設定の「確定した文字の入れ方」(Qt のアプリは既定で貼り付け) と、
    /// 改行を含む文 (改行を Enter として送ると、チャットでは途中で送信される)。
    /// </summary>
    private static SessionResult WithPaste(ImeSessionState state, SessionResult result, Settings settings)
    {
        if (result.Commits.Count == 0) return result;
        var paste = PastePolicy.ShouldPaste(settings, state.Field?.App, PastePolicy.IsQtWindowClass(state.Field?.WindowClass));
        return result with { Commits = result.Commits.Select(edit => edit with { Paste = paste || edit.Text.Contains('\n') }).ToList() };
    }

    /// <summary>OS が変換中の文字を表示のまま確定した: 本体も確定したことにする。文字はもう入っているので、確定し直しも入れない。</summary>
    private static SessionResult CommittedOutside(ImeSessionState state, ImeEnv env)
    {
        Call(state, Env(state, env) with { CanDeleteBackward = false }, c => CompositionController.CommitPending(state.Composition, c));
        CompositionController.ResetContext(state.Composition);
        return Consumed;
    }

    /// <summary>受け持たなくなった (一時停止・動作モードの変更): 変換中の内容は確定して、キーはアプリに通す。</summary>
    private static SessionResult Leave(ImeSessionState state, ImeEnv env) => IsComposing(state) ? CommitPending(state, env) with { Consumed = false } : Pass;

    internal static SessionResult Pass => new(false, [], null);

    internal static SessionResult Consumed => new(true, [], null);
    private const long UserDictionaryCheckMs = 1000;

    /// <summary>入力欄のアプリの設定 (アプリ別設定を反映したもの)。</summary>
    /// <summary>入力欄 (state.Field) のアプリの設定を入れた env。</summary>
    private static ImeEnv ForField(ImeSessionState state, ImeEnv env) => env with { App = env.Settings.ForApp(state.Field?.App) };

    /// <summary>Core を呼び、出した表示を覚える (表示を作り直さない出来事は、この表示を返す)。</summary>
    private static T Call<T>(ImeSessionState state, CompositionEnv composition, Func<CompositionEnv, T> run)
    {
        var result = run(composition);
        if (composition.Output.View is { } shown) state.ShownView = shown.View;
        return result;
    }

    /// <summary>変換ボックスの処理に渡す、今の設定と入力欄の状態。</summary>
    private static CompositionEnv Env(ImeSessionState state, ImeEnv env, ImeField? keyField = null)
    {
        var settings = env.App;
        var lateResults = env.Parts.LateResults();
        var before = CodeLines.LineBefore(state, state.Field);
        CompositionEnv composition = null!;
        OwnCommit? cachedOwn = null;
        var cachedCommits = -1;
        TextContext cachedContext = default!;
        composition = new(env.Parts.Detector, env.Parts.Converter, settings.LearningEnabled ? env.Parts.Services : env.Parts.Services.WithoutLearning(), settings)
        {
            ReadingOf = env.Parts.ReadingOf,
            PrivateField = ImeFields.ForbidsLearning(state.Field),
            ClassifyDirect = env.Parts.ClassifyDirect is { } classify ? (letters, final) => classify(letters, final, settings) : null,
            NowMs = env.TimeMs(),
            Selection = state.Field?.Selection,
            CanDeleteBackward = CanDeleteSurrounding(state),
            Clipboard = () => env.Environment.ClipboardText,
            OtherTipVersion = () => env.Environment.OtherTipVersion,
            NowPlaying = env.Parts.NowPlaying,
            Corrected = env.Parts.Corrected,
            Before = before,
            EditableBefore = keyField is { CanRemove: true, Composing: false, Selection: null or "" } field ? field.Before : null,
            After = state.Field?.After,
            CodeString = CodeLines.CodeInput(state) && CodeLines.CodeLineKind(state, before, settings) == LineKind.String,
            LateResults = lateResults,
            ShowTypingCandidates = state.Field?.ShowTypingCandidates == true,
            Deadline = lateResults ? 0 : long.MaxValue,
            LiveCache = state.Composition.LiveCache,
            Shown = state.ShownView,
            Context = () =>
            {
                var own = state.Composition.Last.Own;
                var commits = composition.Output.Commits.Count;
                if (cachedCommits == commits && ReferenceEquals(cachedOwn, own)) return cachedContext;
                cachedOwn = own;
                cachedCommits = commits;
                return cachedContext = CompositionContext.ContextOf(state.Composition, composition);
            },
        };
        return composition;
    }

    /// <summary>英数 (直接入力) か。true の間はキーをすべてアプリに渡す (Mac の「英数」キー、「かな」キーで戻す)。</summary>
    public static bool Direct(ImeSessionState state) => CompositionController.IsDirect(state.Composition);

    public static bool DirectEnglishWord(ImeSessionState state) => CompositionController.InEnglishWord(state.Composition);

    /// <summary>入力欄が確定済みの文字の削除に対応しているか (Linux の IBus では、対応していないアプリがある)。false なら確定し直さない。</summary>
    public static bool CanDeleteSurrounding(ImeSessionState state) => state.Field?.CanRemove ?? true;

    /// <summary>変換ボックスに何か入っているか。</summary>
    public static bool IsComposing(ImeSessionState state) => CompositionController.IsComposing(state.Composition);

    /// <summary>変換して候補を選んでいるか。</summary>
    public static bool IsConverting(ImeSessionState state) => CompositionController.IsConverting(state.Composition);

    /// <summary>入力中に Ctrl と一緒に押すと、変換ボックスで使うキー。</summary>
    public static IReadOnlyList<int> ComposingControlKeys(ImeSessionState state, ImeEnv env) => CompositionController.ComposingControlKeys(state.Composition, Env(state, env));

    /// <summary>
    /// キーを 1 つ処理する。before / after は入力欄のキャレットの前後の文字列 (分かれば。英語とも日本語とも読める語の判定と変換の文脈に使う)。
    /// 入力モードを切り替えるキーの意味は ImeSession が決めるので、ここでは見ない。
    /// </summary>
    /// <param name="position">押したキーの位置 (<see cref="KeyPress.Position"/>)。</param>
    /// <param name="releaseFollows">ワークアラウンド (ImeEvent.KeyReleased): 離したことは <see cref="HandleKeyUp"/> で届く。false なら押した直後に離したとみなす。</param>
    public static SessionResult ComposeKey(ImeSessionState state, ImeEnv env, int vk, int position, char? ch, bool shift, bool control, bool alt, bool command,
        bool releaseFollows = false, ImeField? keyField = null, char? passedChar = null)
    {
        var settings = env.App;
        var before = CodeLines.LineBefore(state, state.Field);
        // Ctrl・Option・Command と一緒のキーは、変換ボックスが空ならアプリの操作 (コピーなど) なので触らない。
        var modifier = control || alt || command;
        if (CodeLines.ClosesString(state, ch, modifier, before, settings))
        {
            var committed = IsComposing(state) ? CommitPending(state, env) : Pass;
            return committed with { Consumed = false };
        }
        var now = env.TimeMs();
        if (DirectEnglishWord(state) && (EndsEnglishWord(ch) || before is [.., var last] && EndsEnglishWord(last))) CompositionController.LeaveEnglishWord(state.Composition);
        var lineKind = CodeLines.CodeInput(state) && !IsComposing(state) ? CodeLines.CodeLineKind(state, before, settings) : (LineKind?)null;
        var slashAtStart = SlashAtStart(state, ch, modifier, before, lineKind, settings);
        if (Direct(state) && (!settings.DirectModeAutoDetect || DirectEnglishWord(state)) || !settings.Enabled ||
            CodeLines.PassesKey(state, ch, modifier, before, lineKind, settings) || PassesSigilWord(state, ch, modifier, before, lineKind, slashAtStart, settings))
        {
            return Call(state, Env(state, env), c => CompositionController.Pass(state.Composition, c, now));
        }
        RefreshUserDictionary(state, env, now);
        var result = Call(state, Env(state, env, keyField) with { SlashAtStart = slashAtStart }, c => CompositionController.Press(state.Composition, c, new KeyPress(vk, position, ch, shift, control, alt, command, now) { PassedChar = passedChar }, releaseFollows));
        // アプリに渡したキー (変換していないときの BackSpace・矢印・Enter など) はキャレットを動かすかもしれない。
        // 前に確定した語を確定し直さない (消す位置がずれて関係ない文字を消さないように)
        if (!result.Consumed && !IsComposing(state)) ForgetLastCommit(state);
        return result;
    }

    /// <summary>英数で英語と判定した語の続きを終える文字 (英数字・@・_ でない文字)。</summary>
    private static bool EndsEnglishWord(char? c) => c is { } ch && !char.IsAsciiLetterOrDigit(ch) && ch is not ('@' or '_');

    /// <summary>
    /// 打ち始めの / を中黒 (・) にするか。先頭か空白の直後の /command・$skill・@ファイル名 は、変換せずにそのままアプリへ渡す (#193) が、
    /// 文章の入力欄の / は、変換ボックスに ・ として入れる。Space で / にすると、続く名前はそのまま渡す。
    /// コードの中とターミナルの AI の入力行では /command を使うので、打ち始めの / を ・ にしない。
    /// </summary>
    private static bool SlashAtStart(ImeSessionState state, char? ch, bool modifier, string? before, LineKind? lineKind, Settings settings)
    {
        var comment = lineKind == LineKind.Comment;
        var passesSlash = state.Code is not { JapaneseLine: true } && lineKind is LineKind.Code or LineKind.Prompt;
        return !modifier && !IsComposing(state) && ch is '/' && !passesSlash && !SigilWord.InNameAfter(before, comment, settings.EnglishMentions) && settings.SigilWordsDirect &&
            SigilWord.PassesAfter(before, '/', comment, settings.EnglishMentions);
    }

    /// <summary>
    /// 先頭か空白の直後の /command・$skill・@ファイル名 の文字を、変換せずにそのままアプリへ渡すか (#193)。
    /// 自分で確定したパスの後ろは、アプリへ直接入力中の補完名の続きではない。
    /// </summary>
    private static bool PassesSigilWord(ImeSessionState state, char? ch, bool modifier, string? before, LineKind? lineKind, bool slashAtStart, Settings settings) =>
        !slashAtStart && !modifier && !IsComposing(state) && ch is { } c && settings.SigilWordsDirect && before is not null &&
        SigilWord.PassesAfter(before, c, lineKind == LineKind.Comment, settings.EnglishMentions) && !CompositionContext.AfterCommittedPath(state.Composition, before);

    /// <summary>入力欄を作り直さないフロント (Meltype キーボード) でも、外で変えたユーザー辞書を使う。</summary>
    private static void RefreshUserDictionary(ImeSessionState state, ImeEnv env, long now)
    {
        if (IsComposing(state) || now - state.UserDictionaryCheckedMs < UserDictionaryCheckMs) return;
        state.UserDictionaryCheckedMs = now;
        env.UserDictionary?.Refresh();
    }

    /// <summary>
    /// ワークアラウンド (ImeEvent.KeyReleased): releaseFollows を付けて押したキーを離した。親指シフトの親指キー・中指NICOLA のシフトのキーを離したことを、
    /// かな配列に伝える (文字に使わずに離した親指キーは、もとの変換・無変換をする)。
    /// 本体が受け持っている間に Consumed が false なら、保留していた押下と解放をアプリに渡す。
    /// </summary>
    public static SessionResult HandleKeyUp(ImeSessionState state, ImeEnv env, int vk, PhysicalKey? physical) =>
        Call(state, Env(state, env), c => CompositionController.Release(state.Composition, c, vk, Position(vk, physical)));

    /// <summary>
    /// キーの位置 (<see cref="KeyPress.Position"/>)。物理キーが分からないフロント (端末・Android) と文字の無いキーは、仮想キーコードの位置のキーとみなす
    /// (Vk を文字から決めたなら、QWERTY のキーボードでその文字を打つキー)。
    /// </summary>
    private static int Position(int vk, PhysicalKey? physical) => physical?.JisPosition() ?? vk;

    /// <summary>
    /// 変換・無変換・ひらがな/カタカナ キー。設定「入力中のキーの役割を分ける」が ON (無変換は「無変換でカタカナを切り替える」が ON でもよい) で入力中なら、変換ボックスで処理する (issue #199)。
    /// そうでなければ null (ImeSession が英数 / 日本語の切り替えに使う)。
    /// </summary>
    public static SessionResult? HandleRoleKey(ImeSessionState state, ImeEnv env, int vk)
    {
        if (vk is not (VirtualKeys.Convert or VirtualKeys.NonConvert or VirtualKeys.Kana)) return null;
        // 無変換でのカタカナ切り替えは、役割を分ける設定が OFF でも働く (CompositionController 側で NonConvertCyclesKana を見る)
        var settings = env.App;
        if (state.Composition.Scene is not CompositionScene.WithInput input || Direct(state)) return null;
        if (!(settings.SeparateKeyRoles || vk == VirtualKeys.NonConvert && CompositionLifecycle.NonConvertCyclesKana(input, settings))) return null;
        return ComposeKey(state, env, vk, vk, null, false, false, false, false);
    }

    /// <summary>
    /// このセッションの外でキャレットが動いた (OS の IME がアプリに通したキー・クリック・別の入力欄に移った) とき。
    /// 前に確定した語を、次の語の文脈で確定し直さないようにする。
    /// </summary>
    public static void ForgetLastCommit(ImeSessionState state)
    {
        CompositionController.ForgetLastCommit(state.Composition);
    }

    public static void ForgetDirectInput(ImeSessionState state) => CompositionController.ForgetDirectInput(state.Composition);

    /// <summary>フォーカスが外れたときなど。未確定の内容をそのまま確定する。</summary>
    public static SessionResult CommitPending(ImeSessionState state, ImeEnv env)
    {
        var result = Call(state, Env(state, env), c => CompositionController.CommitPending(state.Composition, c));
        CompositionController.ResetContext(state.Composition);
        return result;
    }

    internal static void CancelPending(ImeSessionState state)
    {
        CompositionController.CancelPending(state.Composition);
        state.ShownView = null;
        state.Code = null;
    }

    /// <summary>
    /// 文字を伴わない・扱えないキーを、変換ボックスの状態を変えずにアプリへそのまま渡す (Consumed = false)。
    /// 不正な C ABI の引数で不正な文字列を作らないための経路。
    /// </summary>
    public static SessionResult PassThrough(ImeSessionState state, ImeEnv env) => Call(state, Env(state, env), c => CompositionController.Pass(state.Composition, c, env.TimeMs()));

    /// <summary>
    /// 未確定の内容を確定したうえで、元の OS イベントを 1 回だけアプリへ通す (Consumed = false)。
    /// 補助面の文字 (非 BMP) を char へ切り詰めずに渡すための経路。確定と pass-through を二重に行わない。
    /// </summary>
    public static SessionResult CommitForPassThrough(ImeSessionState state, ImeEnv env) => CommitForPassThrough(state, env, preserveLatinRaw: false, preserveText: false);

    /// <summary>
    /// 結合文字が直前の文字に付くよう、確定する文字列に自動空白を加えない。
    /// 結合アクセントなら、明示的に選択していない ASCII 英字の原文を優先して確定する。
    /// </summary>
    public static SessionResult CommitCombiningForPassThrough(ImeSessionState state, ImeEnv env, bool preserveLatinRaw) =>
        CommitForPassThrough(state, env, preserveLatinRaw, preserveText: true);

    private static SessionResult CommitForPassThrough(ImeSessionState state, ImeEnv env, bool preserveLatinRaw, bool preserveText)
    {
        var result = Call(state, Env(state, env), c => CompositionController.CommitPending(state.Composition, c, consumed: false, preserveLatinRaw, preserveText));
        CompositionController.ResetContext(state.Composition);
        return result;
    }

    /// <summary>入力の内容を変えない出来事 (フォーカス・キャレットの知らせなど) の結果。表示は今のまま (変換中ならその表示)。</summary>
    public static SessionResult Unchanged(ImeSessionState state, ImeEnv env) => Call(state, Env(state, env), c => CompositionController.Current(state.Composition, c));

    /// <summary>背景の変換の結果が届いたとき (IKanjiConverter.ResultReady を入力スレッドに移して呼ぶ)。表示が変わらないなら null (入力していない・候補を開いている)。</summary>
    public static SessionResult? RefreshConversion(ImeSessionState state, ImeEnv env) => Call(state, Env(state, env), c => CompositionController.RefreshConversion(state.Composition, c));

    /// <summary>候補ウィンドウで候補をクリックしたとき。</summary>
    public static SessionResult SelectCandidate(ImeSessionState state, ImeEnv env, int index, bool commitThroughClause = false) =>
        Call(state, Env(state, env), c => CompositionController.SelectCandidate(state.Composition, c, index, commitThroughClause));

    /// <summary>候補の一覧で予測変換の候補をクリックしたとき。その候補を確定する。後ろに並べた入力中の文節の候補なら、その文節までを確定する。</summary>
    public static SessionResult SelectPrediction(ImeSessionState state, ImeEnv env, int index) => Call(state, Env(state, env), c => CompositionController.CommitPredictionAt(state.Composition, c, index));
}

/// <summary>出来事を処理した結果。ExplicitChange は入力モードを明示的に切り替えたか。</summary>
internal readonly record struct Handled(SessionResult Result, bool ExplicitChange = false)
{
    public static implicit operator Handled(SessionResult result) => new(result);
}
