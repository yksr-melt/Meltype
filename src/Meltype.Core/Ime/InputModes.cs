// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Input;
using Meltype.Learning;

namespace Meltype.Ime;

/// <summary>日本語 / 英数の切り替え (モードを切り替えるキー・入力欄ごとのモードの記憶)。</summary>
internal static class InputModes
{
    /// <summary>CapsLock・NumLock・ScrollLock。</summary>
    internal static bool IsLockKey(int vk) => vk is 0x14 or 0x90 or 0x91;

    /// <summary>親指シフトのかな配列 (NICOLA・中指NICOLA・TRON) の親指キー (無変換・変換)。変換ボックスで受け取り、文字に使わずに離したらもとの働きをする。</summary>
    internal static bool IsThumbKey(ImeSessionState state, int vk, Settings settings) =>
        settings.InputStyle == InputStyle.Kana && !ImeSession.Direct(state) && vk is VirtualKeys.Convert or VirtualKeys.NonConvert &&
        settings.KanaLayout is KanaLayout.Nicola or KanaLayout.NakayubiNicola or KanaLayout.Tron;

    /// <summary>入力欄ごとのモードの記憶と、その入力欄の鍵。学習しない入力欄・学習が OFF なら記憶は null。</summary>
    internal static (FieldModes? Modes, string? Key) FieldModeOf(ImeEnv env, ImeField? field) =>
        (ImeFields.ForbidsLearning(field) || !env.Settings.ForApp(field?.App).LearningEnabled ? null : env.Parts.Services.FieldModes,
         FieldModes.KeyOf(field?.App, field?.Element?.ClassName));

    /// <summary>入力欄に入った: まだ何も打っていないことにし、前にこの入力欄で切り替えたモードにする。switches が false (受け持たない・ゲーム) なら切り替えない。</summary>
    internal static void EnterField(ImeSessionState state, ImeEnv env, bool switches, string? before)
    {
        state.Field.FreshFocus = true;
        if (switches && !ImeSession.IsComposing(state) && LearnedMode(env, state.Field.Facts, state.Field.Kind) is { } learned && learned != ShowsJapanese(state, before, env.App))
            Switch(state, env, learned, before, toggle: false);
    }

    /// <summary>
    /// 入力モードを切り替えるキー (ImeOn・ImeOff・設定「入力モード切り替えキー」・半角/全角・英数・かな・変換・無変換) とロックのキー。
    /// 処理したら結果、ほかのキーなら null。
    /// </summary>
    internal static Handled? HandleKey(ImeSessionState state, ImeEnv env, EventContext c, ImeKey key, int vk)
    {
        var settings = c.Settings;
        var before = c.LineBefore;
        var modifiers = Modifiers(key);
        var plain = modifiers == ShortcutModifiers.None;
        if (plain && vk is VirtualKeys.ImeOn or VirtualKeys.ImeOff)
        {
            var japanese = vk == VirtualKeys.ImeOn;
            return key.Repeat || japanese && ShowsJapanese(state, before, settings) ? ImeSession.Consumed : Switch(state, env, japanese, before, toggle: false);
        }
        var toggle = settings.EffectiveToggleShortcuts.Any(shortcut => shortcut.Matches(vk, modifiers));
        // 押しっぱなしで、入力モードを何度も切り替えない
        if (key.Repeat && (toggle || plain && vk is ToggleShortcut.Hankaku or VirtualKeys.OemAttn or VirtualKeys.Kana)) return ImeSession.Consumed;
        // 明示的なモード切り替えでは、英数開始の読みを延長するためだけに残した打鍵を未確定扱いしない。
        if (toggle || plain && ModeKeys.Contains(vk)) CompositionDirectInput.ResumeNormalHold(state.Field.Composition);
        // 変換中の切り替えキーは、変換ボックスのキーとして下で処理する
        if (toggle && ToggleKey(state, env, before) is { } toggled) return toggled;
        // ロックのキーは文字を入れないので、打ちかけに触らずにアプリに通す (切り替えキーに登録したものは、上で切り替えに使った)
        if (IsLockKey(vk)) return ImeSession.PassThrough(state, env);
        if (vk == ToggleShortcut.Hankaku && !key.Ctrl && !key.Alt && !ImeSession.IsComposing(state)) return ImeSession.Consumed;
        if (vk == VirtualKeys.OemAttn && plain) return Switch(state, env, false, before, toggle: false);
        return vk is VirtualKeys.Kana or VirtualKeys.Convert or VirtualKeys.NonConvert && plain ? RoleKey(state, env, c, key, vk) : null;
    }

    /// <summary>設定「入力モード切り替えキー」。入力中は変換ボックスの英字表示の切り替え。変換中は変換ボックスのキーとして使う (Shift+Space は「前の候補へ」)。</summary>
    private static Handled? ToggleKey(ImeSessionState state, ImeEnv env, string? before)
    {
        if (!ImeSession.IsComposing(state)) return Switch(state, env, !ShowsJapanese(state, before, env.App), before, toggle: true);
        if (!ImeSession.IsConverting(state)) return ImeSession.ComposeKey(state, env, VirtualKeys.Kanji, VirtualKeys.Kanji, null, false, false, false, false);
        return null;
    }

    /// <summary>かな・変換・無変換。変換ボックスで使わなければ (<see cref="ImeSession.HandleRoleKey"/>)、日本語 / 英数にする。</summary>
    private static Handled? RoleKey(ImeSessionState state, ImeEnv env, EventContext c, ImeKey key, int vk)
    {
        if (ImeSession.HandleRoleKey(state, env, vk) is { } role) return role;
        var before = c.LineBefore;
        // 入力中の無変換は、英数キーと同じく確定してから英数にする。入力中の変換・かなは変換ボックスのキー
        var switches = ImeSession.IsComposing(state) ? vk == VirtualKeys.NonConvert
            : !(vk == VirtualKeys.Convert && ShowsJapanese(state, before, env.App) && c.Field?.Selection is { Length: > 0 });
        if (!switches || IsThumbKey(state, vk, env.App)) return null;
        return key.Repeat ? ImeSession.Consumed : Switch(state, env, vk != VirtualKeys.NonConvert, before, toggle: false);
    }

    /// <summary>入力欄で前に切り替えたモード (日本語なら true)。覚えていない・ゲームなら null。</summary>
    public static bool? LearnedMode(ImeEnv env, ImeField? field, FieldKind kind) =>
        !kind.OutsideChat && FieldModeOf(env, field) is ({ } modes, { } key) ? modes.Get(key) : null;

    /// <summary>
    /// 入力欄に入ってまだ何も打たないうちに切り替えたら、その入力欄のモードとして覚える。打ち始めたら (文字のキー・確定) 覚えない
    /// (英単語を 1 つだけ英数で打つ、などの一時的な切り替え)。
    /// </summary>
    internal static void RememberFieldMode(ImeSessionState state, ImeEvent e, SessionResult result, bool explicitChange, bool wasJapanese, bool japanese,
        FieldModes? fieldModes, string? fieldKey)
    {
        if (!state.Field.FreshFocus) return;
        if (explicitChange && japanese != wasJapanese && fieldKey is not null) fieldModes?.Remember(fieldKey, japanese);
        if (ImeSession.IsComposing(state) || result.Commits.Count > 0 || e is ImeEvent.KeyPressed { Key.Ch: > 0 } or ImeEvent.KeyPressed { Key.Text: not null }) state.Field.FreshFocus = false;
    }

    /// <summary>
    /// 表示するモードを japanese にする。変換中なら確定してから。日本語にするときは、コードの行もその行だけ日本語にする。
    /// 英数にするとき、toggle (日本語 ⇔ 英数の切り替え) は、日本語にしていたコードの行を英数に戻すだけで IME を開いたままにする。
    /// そうでなければ (英数キー・無変換) 直接入力にする。
    /// </summary>
    internal static Handled Switch(ImeSessionState state, ImeEnv env, bool japanese, string? before, bool toggle)
    {
        var result = ImeSession.IsComposing(state) ? ImeSession.CommitPending(state, env) : ImeSession.Consumed;
        if (japanese)
        {
            CompositionController.SetDirect(state.Field.Composition, false);
            if (CodeLines.CodeEnglishAt(state, before, env.App)) CodeLines.SetCodeLine(state, true, before, env.App);
        }
        else
        {
            var codeLineReset = CodeLines.SetCodeLine(state, false, before, env.App);
            if (!toggle || !codeLineReset) CompositionController.SetDirect(state.Field.Composition, true);
        }
        return new(result, ExplicitChange: true);
    }

    internal static bool ShowsJapanese(ImeSessionState state, string? before, Settings settings) => !ImeSession.Direct(state) && !CodeLines.CodeEnglishAt(state, before, settings);

    internal static ShortcutModifiers Modifiers(ImeKey key) =>
        (key.Shift ? ShortcutModifiers.Shift : 0) | (key.Ctrl ? ShortcutModifiers.Control : 0) |
        (key.Alt ? ShortcutModifiers.Alt : 0) | (key.Command ? ShortcutModifiers.Win : 0);

    /// <summary>設定によらず受け取る、モードを切り替えるキー (半角/全角 の 3 つのキーコード・英数・かな・変換・無変換・ImeOn・ImeOff)。</summary>
    internal static readonly int[] ModeKeys =
        [ToggleShortcut.Hankaku, VirtualKeys.OemAuto, VirtualKeys.OemEnlw, VirtualKeys.OemAttn, VirtualKeys.Kana, VirtualKeys.Convert, VirtualKeys.NonConvert, VirtualKeys.ImeOn, VirtualKeys.ImeOff];
}
