// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

import AppKit

/// 設定アプリ (Meltype Settings.app)。install.sh は ~/Applications に、Homebrew は /Applications に入れるので、場所ではなく bundle ID で探す。
enum SettingsApp {
    static var url: URL? {
        NSWorkspace.shared.urlForApplication(withBundleIdentifier: "io.github.yksr-melt.Meltype.Settings")
    }

    /// 設定アプリを開く。もう開いていれば前に出すだけで、arguments は渡らない。
    static func open(_ url: URL, arguments: [String] = []) {
        let configuration = NSWorkspace.OpenConfiguration()
        configuration.arguments = arguments
        NSWorkspace.shared.openApplication(at: url, configuration: configuration)
    }
}
