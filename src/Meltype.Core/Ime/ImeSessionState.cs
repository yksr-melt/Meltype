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

    public FieldKind Kind = FieldKind.Text.Instance;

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
}

/// <summary>出来事の始めに決めた文脈。出来事を処理する間は変えない。フロントに返す状態は、出来事の後の状態から決める。</summary>
/// <param name="Field">この出来事に付いてきた入力欄 (無ければ null)。キャレットの前 (定型文・確定し直しの照合)・選択は、これだけを使う。</param>
/// <param name="Settings">アプリ別設定を反映したもの。</param>
/// <param name="Kind">文脈を決めたときの入力欄の種類。<see cref="FieldKind.Code.JapaneseLine"/> は出来事の途中 (半角/全角) でも変わるので、今の値は <see cref="FieldSession.Kind"/> を読む。</param>
/// <param name="LineBefore">コードの行の判断に使うキャレットの前 (<see cref="CodeLines.LineBefore"/>)。</param>
/// <param name="Japanese">表示するモードが日本語か。</param>
/// <param name="Active">入力を受け持つか。</param>
internal sealed record EventContext(ImeField? Field, Settings Settings, FieldKind Kind, string? LineBefore, bool Japanese, bool Active);
