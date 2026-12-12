// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype.Ime;

/// <summary>入力欄の性質 (パスワード欄・ターミナル・学習しない欄) と、入力を受け持つか。</summary>
internal static class ImeFields
{
    /// <summary>
    /// パスワード欄か。
    /// ワークアラウンド: ターミナルの sudo・ssh は、パスワードを尋ねていることを OS に知らせない (エコーを止めるだけ) ので、
    /// キャレットの前の行がパスワードのプロンプトならパスワード欄とする (#1201)。
    /// </summary>
    internal static bool IsPassword(ImeField? field) =>
        field is not null && (field.Traits.Contains(ImeTrait.Password) ||
            field.Before is { } before && IsTerminal(field) && LineContext.IsPasswordPrompt(before));

    /// <summary>
    /// ターミナルか。ImeTrait.Terminal は IBus・fcitx5・meltype-tty しか送らないので、Windows・macOS のためにアプリ・要素の名前でも見る。
    /// アプリ別設定の種類は見ない (種類を「一般」にしたターミナルでも、パスワードは日本語にしない)。
    /// </summary>
    internal static bool IsTerminal(ImeField field) =>
        field.Traits.Contains(ImeTrait.Terminal) || field.App is { } app && LineContext.ClassifyFocus(app, field.Element) == CodeFocus.Terminal;

    internal static bool ForbidsLearning(ImeField? field) => IsPassword(field) || field?.Traits.Contains(ImeTrait.Private) == true;

    /// <summary>
    /// この入力欄で入力を受け持つか。設定「動作モード」がこのフロントの入力方式で、一時停止中・アプリ別設定で OFF・ゲーム (Meltype キーボード)・パスワード欄・
    /// 日本語以外の入力言語 (設定)・メールアドレスと数字の入力欄・フロントが文字を送れない所・入力欄でない所 (アプリ別設定で「入力欄とみなす」アプリとターミナルを除く) でない。
    /// </summary>
    public static bool IsActive(IImeEnvironment environment, Settings settings, ImeField? field, FieldKind kind)
    {
        var traits = field?.Traits ?? [];
        var app = field?.App;
        return (environment.InputMethod is not { } method || settings.Mode == method) && settings.Enabled &&
            !IsPassword(field) && !traits.Contains(ImeTrait.Email) && !traits.Contains(ImeTrait.Numeric) && !traits.Contains(ImeTrait.Unreachable) &&
            !(settings.JapaneseKeyboardOnly && traits.Contains(ImeTrait.OtherLanguage)) &&
            !(traits.Contains(ImeTrait.NonText) && kind is not FieldKind.Game { Chat: true } && !settings.TreatsAsTextInput(app) && !(app is not null && LineContext.TerminalProcesses.Contains(app))) &&
            settings.IsAppEnabled(app) && !(environment.InputMethod == InputMode.Keyboard && kind.OutsideChat);
    }

    /// <summary>
    /// 入力欄に入ったことを、入力モードの表示で知らせるか。OS のシェルの画面 (GNOME のアプリ一覧の検索欄など) は、
    /// 開くアニメーションの途中のキャレットの位置しか知らせてこないので、入ったときは出さない。
    /// </summary>
    public static bool AnnouncesFocus(ImeEvent e) => e is ImeEvent.WithCaret { Caret.FocusEntered: true } && !ShellApps.Contains(e.Field?.App ?? "");

    internal static readonly HashSet<string> ShellApps = new(StringComparer.Ordinal) { "gnome-shell" };
}
