// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Tests;

/// <summary>更新したあとの初めての起動で、リリースノートを出すか。</summary>
public static class ReleaseNotesStartupTests
{
    [StaFact]
    public static void ReleaseNotes_StartupShowsOnceAndRespectsAutoShow()
    {
        var updated = new Config.AppState { ReleaseNotesShown = "1.6.0" };
        Assert.True(!UI.TrayApplicationContext.TakeReleaseNotes(updated, "1.7.0", firstRun: false, autoShow: false), "設定が OFF なら自動では出さない");
        Assert.Equal("1.7.0", updated.ReleaseNotesShown, "出さなくても、その版は見せたことにする");
        Assert.True(!UI.TrayApplicationContext.TakeReleaseNotes(updated, "1.7.0", firstRun: false, autoShow: true), "同じ版は二度出さない");

        Assert.True(UI.TrayApplicationContext.TakeReleaseNotes(new Config.AppState { ReleaseNotesShown = "1.6.0" }, "1.7.0", firstRun: false, autoShow: true), "ON なら更新後に出す");
        Assert.True(!UI.TrayApplicationContext.TakeReleaseNotes(new Config.AppState(), "1.7.0", firstRun: true, autoShow: true), "初めての起動では出さない");
    }
}
