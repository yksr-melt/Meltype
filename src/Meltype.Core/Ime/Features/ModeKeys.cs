// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Input;

namespace Meltype.Ime.Features;

/// <summary>
/// 入力モードを切り替えるキー。キーの意味は、どの OS のフロントでもここで決める。
///   設定「入力モード切り替えキー」: 日本語 ⇔ 英数。入力中は変換ボックスの英字表示の切り替え、変換中は変換ボックスのキー (Shift+Space は「前の候補へ」)
///   半角/全角 (切り替えキーに無いとき): 何もしない (アプリに通すと PowerShell (PSReadLine) が @ として入れる)
///   英数: 英数にする (変換中なら確定してから)
///   かな (ひらがな/カタカナ): 日本語にする
///   変換・無変換: 変換していないときに日本語 / 英数にする。日本語で文字を選んでいれば、変換は選んだ文字の再変換。親指シフトの配列では親指キー
///   かな・変換・無変換は、設定「入力中のキーの役割を分ける」が ON で変換中なら、変換ボックスで使う
/// 日本語 ⇔ 英数の切り替えは、表示しているモードを入れ替える。コードの行 (英数のまま通る所) で日本語にすると、その行を日本語にする (<see cref="SessionCore.Switch"/>)。
/// </summary>
internal sealed class ModeKeys : StatelessMiddleware<SessionCore>
{
    public override TurnOutput Handle(Turn<SessionCore> turn, Next<SessionCore> next) =>
        turn.Active && turn.Key is { } key && HandleKey(turn.Core, key.Key, key.Vk, turn.Event.Field) is { } handled ? handled : next(turn);

    /// <summary>入力モードを切り替えるキーとロックのキー。処理したら結果、ほかのキーなら null。</summary>
    private static TurnOutput? HandleKey(SessionCore core, ImeKey key, int vk, ImeField? field)
    {
        var settings = core.Settings;
        var modifiers = InputModes.Modifiers(key);
        var plain = modifiers == ShortcutModifiers.None;
        if (plain && vk is VirtualKeys.ImeOn or VirtualKeys.ImeOff)
        {
            var japanese = vk == VirtualKeys.ImeOn;
            return key.Repeat || japanese && core.ShowsJapanese() ? SessionCore.Consumed : core.Switch(japanese, toggle: false);
        }
        var toggle = settings.EffectiveToggleShortcuts.Any(shortcut => shortcut.Matches(vk, modifiers));
        // 押しっぱなしで、入力モードを何度も切り替えない
        if (key.Repeat && (toggle || plain && vk is ToggleShortcut.Hankaku or VirtualKeys.OemAttn or VirtualKeys.Kana)) return SessionCore.Consumed;
        // 英数で判定中の文字はすでにアプリに渡した。未確定入力として扱うと、半角/全角が変換ボックスに届き、日本語に切り替わらない (#3134)。
        if (core.State.Composition.Scene is CompositionScene.Judging && (toggle || plain && InputModes.ModeKeys.Contains(vk)))
            CompositionDirectInput.ReleaseAsEnglish(core.State.Composition);
        // 変換中の切り替えキーは、変換ボックスのキーとして下で処理する
        if (toggle && ToggleKey(core) is { } toggled) return toggled;
        // ロックのキーは文字を入れないので、打ちかけに触らずにアプリに通す (切り替えキーに登録したものは、上で切り替えに使った)
        if (InputModes.IsLockKey(vk)) return core.PassThrough();
        if (vk == ToggleShortcut.Hankaku && !key.Ctrl && !key.Alt && !core.IsComposing) return SessionCore.Consumed;
        if (vk == VirtualKeys.OemAttn && plain) return core.Switch(false, toggle: false);
        return vk is VirtualKeys.Kana or VirtualKeys.Convert or VirtualKeys.NonConvert && plain ? RoleKey(core, key, vk, field) : null;
    }

    /// <summary>設定「入力モード切り替えキー」。入力中は変換ボックスの英字表示の切り替え。変換中は変換ボックスのキーとして使う (Shift+Space は「前の候補へ」)。</summary>
    private static TurnOutput? ToggleKey(SessionCore core)
    {
        if (!core.IsComposing) return core.Switch(!core.ShowsJapanese(), toggle: true);
        if (!core.IsConverting) return core.ComposeKey(VirtualKeys.Kanji, VirtualKeys.Kanji, null, false, false, false, false);
        return null;
    }

    /// <summary>かな・変換・無変換。変換ボックスで使わなければ (<see cref="SessionCore.HandleRoleKey"/>)、日本語 / 英数にする。</summary>
    private static TurnOutput? RoleKey(SessionCore core, ImeKey key, int vk, ImeField? field)
    {
        if (core.HandleRoleKey(vk) is { } role) return role;
        // 入力中の無変換は、英数キーと同じく確定してから英数にする。入力中の変換・かなは変換ボックスのキー
        var switches = core.IsComposing ? vk == VirtualKeys.NonConvert
            : !(vk == VirtualKeys.Convert && core.ShowsJapanese() && field?.Selection is { Length: > 0 });
        if (!switches || IsThumbKey(core, vk)) return null;
        return key.Repeat ? SessionCore.Consumed : core.Switch(vk != VirtualKeys.NonConvert, toggle: false);
    }

    /// <summary>親指シフトのかな配列 (NICOLA・中指NICOLA・TRON) の親指キー (無変換・変換)。変換ボックスで受け取り、文字に使わずに離したらもとの働きをする。</summary>
    private static bool IsThumbKey(SessionCore core, int vk) =>
        core.Settings.InputStyle == InputStyle.Kana && !core.Direct && vk is VirtualKeys.Convert or VirtualKeys.NonConvert &&
        core.Settings.KanaLayout is KanaLayout.Nicola or KanaLayout.NakayubiNicola or KanaLayout.Tron;
}
