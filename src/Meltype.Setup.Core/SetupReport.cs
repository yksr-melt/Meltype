// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Setup;

public enum StepState { Pending, Running, Done, Skipped, Failed }

/// <summary>
/// 入れる・外す処理 (<see cref="Installer"/>・<see cref="Uninstaller"/>) が、いまの手順と作業を知らせる先。
/// 手順は <see cref="Installer.Steps"/>・<see cref="Uninstaller.Steps"/> の番号。ウィザードは手順の一覧に印を付け、作業 (展開しているファイルなど) を下に出す。
/// 呼ぶのは処理を動かしているスレッド (画面のスレッドとは限らない)。どの手順もログにも書く。
/// </summary>
public sealed class SetupReport(SetupLog log, IReadOnlyList<string> steps, Action<int, StepState>? step = null, Action<string, double?>? detail = null)
{
    private int _running = -1;

    /// <summary>実行中の手順の作業 (展開しているファイルなど) と、その手順の進み具合 (0〜1。分からなければ null)。</summary>
    public void Detail(string text, double? fraction = null) => detail?.Invoke(text, fraction);

    /// <summary>手順 index を実行する。例外なら、その手順を失敗にして投げ直す。</summary>
    public void Run(int index, Action action)
    {
        Set(index, StepState.Running);
        action();
        Set(index, StepState.Done);
    }

    public void Skip(int index) => Set(index, StepState.Skipped);

    /// <summary>実行中の手順を失敗にする (失敗したときの後片付けから呼ぶ)。</summary>
    public void FailRunning()
    {
        if (_running >= 0) Set(_running, StepState.Failed);
    }

    public void Set(int index, StepState state)
    {
        _running = state == StepState.Running ? index : -1;
        if (state != StepState.Pending) log.Write($"[{state}] {steps[index]}");
        step?.Invoke(index, state);
    }
}
