// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

// テストは判定器 (Detection.CompositionDetector.CreateDefault() など) と設定を static で共有しているので、並列に実行しない
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]
