// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Composition;

/// <summary>出来事をまたいで残す出力の状態 (データだけ)。処理は <see cref="CompositionOutput"/> の関数が受け取って書き換える。</summary>
internal sealed class CompositionOutputState
{
    /// <summary>最後に出した表示 (隠したら null)。表示を作り直さない出来事は、この表示を返す。</summary>
    public CompositionView? View;
}

/// <summary>出来事 1 つの出力 (入力欄への書き込み・キーをアプリに通すか)。出来事ごとの <see cref="CompositionEnv"/> と一緒に作る。</summary>
internal sealed class EventOutput
{
    public readonly List<TextEdit> Commits = [];

    public int PendingDelete;

    public string? PendingExpect;

    /// <summary>今のキーをアプリに通すか。</summary>
    public bool PassedCurrent;

    /// <summary>この出来事で確定して学習すること (確定した順)。</summary>
    public readonly List<LearningEffect> Learned = [];
}
