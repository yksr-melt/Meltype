// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype.Tests;

public static class InputSuspensionTests
{
    [Fact]
    public static void JapaneseOnly_Persists()
    {
        using var directory = new TempDirectory();
        var path = directory.Write("config.json", "{}");
        Assert.True(!Settings.Load(path).JapaneseKeyboardOnly, "既存の設定ファイルでは OFF");
        new Settings { JapaneseKeyboardOnly = true }.Clone().Normalize().Save(path);
        Assert.True(Settings.Load(path).JapaneseKeyboardOnly, "保存・複製・読み込みで設定が残る");
    }
}
