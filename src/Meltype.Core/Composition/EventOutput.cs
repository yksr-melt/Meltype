// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Composition;

/// <summary>出来事 1 つの出力 (入力欄への書き込み・キーをアプリに通すか)。出来事ごとの <see cref="CompositionEnv"/> と一緒に作る。</summary>
internal sealed class EventOutput
{
    public readonly List<TextEdit> Commits = [];

    public int PendingDelete;

    public string? PendingExpect;

    /// <summary>今のキーをアプリに通すか。</summary>
    public bool PassedCurrent;

    /// <summary>この出来事で出した表示 (隠したら View が null)。null なら前の表示 (<see cref="CompositionEnv.Shown"/>) のまま。</summary>
    public ShownView? View;

    /// <summary>この出来事で確定して学習すること (確定した順)。</summary>
    public readonly List<LearningEffect> Learned = [];
}

/// <summary>出した表示 (隠したら null)。</summary>
internal sealed record ShownView(CompositionView? View);
