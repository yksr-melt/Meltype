// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;

namespace Meltype.Ime;

/// <summary><see cref="ImeSession"/> の処理が使う、入力欄の状態でないもの。<see cref="ImeHost"/> が出来事ごとに渡す。</summary>
/// <param name="Settings">設定 (config.json)。出来事の始めに 1 回読んだもの。アプリ別設定は入力欄のアプリで反映する。</param>
internal sealed record ImeEnv(IImeEnvironment Environment, SessionParts Parts, Settings Settings)
{
    /// <summary>入力欄のアプリの設定 (アプリ別設定を反映したもの)。ImeSession の入口 (Handle・Close) で、入力欄が決まったら 1 回作る。</summary>
    public Settings App { get; init; } = Settings;

    public UserDictionary? UserDictionary => Parts.Services.UserDictionary;

    /// <summary>今の時刻 (ミリ秒)。</summary>
    public long NowMs => Parts.Time.GetTimestamp() / (Parts.Time.TimestampFrequency / 1000);
}

/// <summary>入力欄をまたいで持つ状態と、今の入力欄の状態 (<see cref="Field"/>)。データだけで、処理は <see cref="ImeSession"/> の関数が受け取って書き換える。</summary>
internal sealed class ImeSessionState
{
    public FieldSession Field = new(direct: false);

    public long UserDictionaryCheckedMs;
}

/// <summary>入力欄の中身から作った状態。パスワード欄に入ったら、入力モード (<see cref="CompositionState.Direct"/>) だけを引き継いで作り直す。</summary>
internal sealed class FieldSession
{
    /// <summary>何も入っていない入力欄の状態。direct は入力モード (英数か)。</summary>
    public FieldSession(bool direct) => Composition = new CompositionState { Direct = direct };

    public ImeField? Facts;

    // 直前に入れた定型文 (すぐに Esc を押したら、打った ;名前 に戻す)
    public (string Text, string Typed)? LastSnippet;

    // 前の出来事の入力欄がゲームだった
    public bool Game;

    // ---- 左右の Alt の単独押し (設定「左 Alt で英数 / 右 Alt で日本語」) ----
    // 押している左右の Alt と、単独押しにしない理由 (null なら、まだ単独押しの途中)
    public int AltDown;

    public string? AltNotAlone;

    // 最後に出した表示 (隠したら null)。表示を作り直さない出来事は、この表示を返す (CompositionEnv.Shown)
    public CompositionView? ShownView;

    // 前の応答の一覧が予測変換の候補だった (select の番号を読むため)
    public bool ListedPredictions;

    public bool UnreadableCode;

    // 入力欄に入ってから、まだ何も打っていない (この間に切り替えたモードを、入力欄のモードとして覚える)
    // セッションはキーで作るので、作ったときはまだ何も打っていない
    public bool FreshFocus = true;

    // ワークアラウンド: この入力欄の今の行のうち、本体が知っている文字 (通したキーの文字と確定した文字)。
    // キャレットが打つ以外で動いたら、空 (作ったときと同じ状態) に戻す
    public readonly StringBuilder Line = new();

    // ---- 変換ボックスへの入力 (コードの行・/command・英数状態) ----
    public readonly CompositionState Composition;

    /// <summary>
    /// コードの入力欄 (コードの入力欄でなければ null)。コードの入力欄ではコメント・文字列以外を直接入力する。コメント・文字列の中かは、
    /// フロントが渡すキャレットの前の文字 (before) だけで決め、打ったキーから行を追いかけない。
    /// </summary>
    public CodeField? Code;
}

/// <summary>
/// コードの入力欄。Terminal はターミナルか。JapaneseLine は 半角/全角 で、コードの行でも日本語にしている (改行しても続ける。Meltype キーボードと同じ)。
/// エディターとターミナルを行き来したら・コードの入力欄に入り直したら、JapaneseLine は false から始める。
/// </summary>
internal sealed record CodeField(bool Terminal, bool JapaneseLine = false);
