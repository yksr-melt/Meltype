// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.app.Activity
import android.os.Bundle

/**
 * 履歴パネルの青い「クリップボードへのアクセスを許可する」ボタンから呼ばれる軽量な透過 Activity。
 * 写真権限（最近のスクリーンショット取得用）の OS ダイアログを表示し、応答を受けたら即座に閉じて元のアプリへ戻る。
 */
class ClipboardPermissionActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val source = RecentScreenshotSource(this)
        if (source.hasFullImageAccess()) {
            source.setEnabled(true)
            finishWithoutAnimation()
            return
        }
        if (savedInstanceState == null) {
            requestPermissions(RecentScreenshotSource.requiredPermissions(), REQUEST_PHOTO_ACCESS)
        }
    }

    override fun onRequestPermissionsResult(
        requestCode: Int,
        permissions: Array<out String>,
        grantResults: IntArray,
    ) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode != REQUEST_PHOTO_ACCESS) return
        val source = RecentScreenshotSource(this)
        source.setEnabled(source.hasFullImageAccess())
        finishWithoutAnimation()
    }

    private fun finishWithoutAnimation() {
        finish()
        @Suppress("DEPRECATION")
        overridePendingTransition(0, 0)
    }

    private companion object {
        const val REQUEST_PHOTO_ACCESS = 7215
    }
}
