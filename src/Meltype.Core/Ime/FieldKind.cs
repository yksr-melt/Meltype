// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype.Ime;

/// <summary>入力欄の種類。入力欄の事実とアプリ別設定から、出来事の始めに決める (<see cref="Of"/>)。</summary>
internal abstract record FieldKind
{
    private FieldKind() { }

    public sealed record Text : FieldKind
    {
        public static readonly Text Instance = new();
    }

    /// <summary>
    /// コードの入力欄。コメント・文字列以外を直接入力する。コメント・文字列の中かは、フロントが渡すキャレットの前の文字 (before) だけで決め、打ったキーから行を追いかけない。
    /// JapaneseLine は 半角/全角 で、コードの行でも日本語にしている (改行しても続ける。Meltype キーボードと同じ)。
    /// エディターとターミナルを行き来したら・コードの入力欄に入り直したら、JapaneseLine は false から始める。
    /// </summary>
    public sealed record Code(bool Terminal, bool JapaneseLine = false) : FieldKind;

    /// <summary>
    /// ゲーム。Chat はチャット欄が開いているか (ImeTrait.ImeContext。Meltype IME・macOS・Linux のフロントは送らないので false)。
    /// Meltype キーボードはチャット欄が開いている間だけ受け持つ。Meltype IME・macOS・Linux のフロントは OS の IME そのものなので、止めるとチャットで日本語を打てなくなる (#1805)。
    /// 受け持ったまま英数で始め、英数ではキーを横取りしない (自動判定もしない) ので、操作のキーはそのままゲームに届く。
    /// 仕様と OS ごとの事実は docs/dev/TEXT_ENTRY.md。変更したら同じ PR で更新する。
    /// </summary>
    public sealed record Game(bool Chat) : FieldKind;

    /// <summary>チャット欄の開いていないゲームか。英数で始め、自動判定と入力欄ごとのモードを止める。</summary>
    public bool OutsideChat => this is Game { Chat: false };

    /// <summary>
    /// 入力欄の種類。field が null (出来事に入力欄が付いていない) なら previous のまま。
    /// コードの入力欄は、打つと開く補完の一覧 (VS Code など) に移っただけなら previous のまま。
    /// </summary>
    public static FieldKind Of(Settings settings, ImeField? field, FieldKind previous)
    {
        if (field is null) return previous;
        if (settings.IsGame(field.App, field.Traits.Contains(ImeTrait.Game))) return new Game(field.Traits.Contains(ImeTrait.ImeContext));
        return CodeLines.CodeFocusOf(field, settings) switch
        {
            null => previous is Game ? Text.Instance : previous,
            CodeFocus.None => Text.Instance,
            var focus => previous is Code code && code.Terminal == (focus == CodeFocus.Terminal) ? code : new Code(focus == CodeFocus.Terminal),
        };
    }
}
