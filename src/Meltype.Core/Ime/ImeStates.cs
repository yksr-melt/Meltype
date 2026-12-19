// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Input;

namespace Meltype.Ime;

/// <summary>フロントに返す状態 (受け取るキー・入力モードの表示)。</summary>
internal static class ImeStates
{
    /// <summary>入力モードを表示する時間。</summary>
    internal const int ModeIndicatorMs = 1200;

    /// <summary>入力の本体を作る前 (まだ打っていない入力欄) の状態。</summary>
    /// <param name="entered">入力欄に入ったことを知らせる (<see cref="AnnouncesFocus"/>。設定によっては入力モードを表示する)。</param>
    public static ImeState InitialState(bool active, bool open, Settings settings, ImeField? field, bool entered, long rev)
    {
        var game = ImeFields.IsGame(field);
        // ゲームのチャット欄は、OS の IME が閉じていても日本語で始める (GameChat と同じ)
        open = ImeFields.IsGameChat(field) || open && !game;
        // 最初のキーを打つ前でも、コードの行では IME を開いたまま英数を表示する (#1674)。
        var japanese = active && open && (field is null || !CodeLines.StartsInCode(field, settings));
        return new()
        {
            HandlesInput = active,
            ImeOpen = open,
            LanguageMode = japanese ? ImeLanguageMode.Japanese : ImeLanguageMode.Alphanumeric,
            ModeIndicatorMs = active && entered && settings.EffectiveModeIndicator == ModeIndicatorTiming.OnSwitchAndFocus ? ModeIndicatorMs : 0,
            Capture = Capture(active, !open, japanese, false, settings, game, [], []),
            Revision = rev,
        };
    }

    internal static ImeCapture Capture(bool active, bool direct, bool japanese, bool directEnglishWord, Settings settings, bool game,
        IEnumerable<int> composingControlKeys, IReadOnlyList<int> snippetKeys)
    {
        if (!active) return new ImeCapture();
        // 修飾キー単独の割り当ては使えない (設定の読み込みで外す)。左右の Alt の単独押しは AltKeys
        var keys = settings.EffectiveToggleShortcuts.Where(shortcut => !ToggleShortcut.IsModifier(shortcut.Key))
            .Select(shortcut => new ImeShortcut(shortcut.Key, (int)shortcut.Modifiers))
            .Concat(InputModes.ModeKeys.Select(key => new ImeShortcut(key, 0)))
            .ToList();
        // 英数でもローマ字を見分ける (英語の語を打っている途中は、続きの英字をそのまま通す)
        // ゲームの英数では判定しない: 英字を受け取って送り直すと、移動のキーが一回目に反応しない・離しても押したままになる (#1447)
        var detects = settings.DirectModeAutoDetect && settings.AutoDetection && !game;
        // 使わない Shift+Space を受け取ると、TSF では送り直しも PreserveKey で受け取り、アプリに届かない (#1883)。
        // 英数でも、コードの行でも、全角スペースにしないので受け取らない
        if (japanese)
        {
            keys.Add(new ImeShortcut(VirtualKeys.Space, (int)ShortcutModifiers.Shift));
            if (settings.SpaceWidth == SpaceWidth.FullWidth) keys.Add(new ImeShortcut(VirtualKeys.Space, 0));
        }
        keys.AddRange(snippetKeys.Select(key => new ImeShortcut(key, 0)));
        return new ImeCapture
        {
            PrintableAscii = !direct || detects,
            PrintableAsciiExcept = direct && directEnglishWord ? EnglishWordCharacters : "",
            KanaKeys = japanese && settings.InputStyle == InputStyle.Kana ? JisKeys.Vks : [],
            Shortcuts = keys.Distinct().ToList(),
            CtrlKeysWhileComposing = composingControlKeys.Select(key => new ImeShortcut(key, (int)ShortcutModifiers.Control)).ToList(),
            KeyReleases = settings.InputStyle == InputStyle.Kana && settings.KanaLayout is KanaLayout.Nicola or KanaLayout.NakayubiNicola or KanaLayout.Tron,
            AltKeys = settings.AltKeysSwitchKeyboard,
        };
    }

    /// <summary>英語の語の続きとして、英数のままアプリに通す文字。</summary>
    internal const string EnglishWordCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789@_";
}
