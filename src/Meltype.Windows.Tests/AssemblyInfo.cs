// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

// テストは Meltype.exe と同じく STA で動かす ([StaFact]。クリップボードと WinForms は STA でないと動かない)。
// クリップボードとフォーカスはプロセスの外と共有しているので、並列に実行しない
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]
