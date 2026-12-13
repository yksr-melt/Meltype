// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;

namespace Meltype.Ime.Features;

/// <summary>
/// <see cref="ImeSession"/> に刺さる機能。ImeSession は出来事ごとに、<see cref="SessionFeatures.All"/> の順に各フックを呼ぶ。
/// ImeSession は個々の機能を知らない。機能の状態は <see cref="ImeSessionState"/> の機能ごとのフィールドに置き、ほかの機能の状態は読まない。
/// 機能どうしで要る事実 (キャレットの前・受け持つか) は <see cref="SessionTurn"/> で受け取る。
/// フックが足りない機能は、フックを足す前に機能の設計を見直す (機能ごとのフックを足すと、ImeSession が機能を知る形に戻る)。
/// </summary>
internal interface ISessionFeature
{
    /// <summary>受け持つ入力欄の出来事を処理する前。入力欄の事実を、自分の状態と入力モードに反映する。パスワード欄では呼ばない。</summary>
    void Begin(ImeSessionState state, ImeEnv env, SessionTurn turn) { }

    /// <summary>受け持つ入力欄で押したキー (入力モードを切り替えるキーを除く)。処理したら結果、ほかのキーなら null (次の機能・変換ボックスへ)。</summary>
    Handled? Key(ImeSessionState state, ImeEnv env, SessionTurn turn, ImeKey key, int vk) => null;

    /// <summary>受け持つ入力欄で離したキー。処理したら結果、ほかのキーなら null。</summary>
    Handled? KeyUp(ImeSessionState state, ImeEnv env, SessionTurn turn, ImeKeyRelease key) => null;

    /// <summary>フロントに返す前の結果を書き換える。</summary>
    SessionResult MapResult(ImeSessionState state, ImeEnv env, SessionTurn turn, SessionResult result) => result;

    /// <summary>出来事を処理した後。結果を見て、自分の状態と入力モードを更新する。</summary>
    void End(ImeSessionState state, ImeEnv env, SessionTurn turn, TurnOutcome outcome) { }

    /// <summary>何も打っていないときもフロントから受け取るキー (修飾キーなし)。</summary>
    IEnumerable<int> CapturedKeys(ImeSessionState state, ImeEnv env, SessionTurn turn, SessionResult result) => [];

    /// <summary>パスワード欄に入った。入力欄の中身に由来する状態を捨てる。</summary>
    void Forget(ImeSessionState state) { }
}

/// <summary>出来事 1 つ分の、機能が読める事実。Before はコードの行の判断と変換の文脈に使うキャレットの前 (<see cref="CodeLines.LineBefore"/>)。</summary>
internal readonly record struct SessionTurn(ImeEvent Event, bool Active, string? Before);

/// <summary>出来事を処理した結果。WasComposing・WasJapanese は処理する前の値。</summary>
internal readonly record struct TurnOutcome(Handled Handled, SessionResult Result, bool WasComposing, bool WasJapanese);
