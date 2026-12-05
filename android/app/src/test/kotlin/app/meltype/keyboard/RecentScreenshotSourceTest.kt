// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.clipboard.RecentScreenshotSource
import kotlin.test.Test
import kotlin.test.assertEquals

class RecentScreenshotSourceTest {
    @Test fun screenshotPathUsesDataOnApi26Through28AndRelativePathFrom29() {
        for (api in 26..28) assertEquals("_data", RecentScreenshotSource.screenshotPathColumn(api))
        assertEquals("relative_path", RecentScreenshotSource.screenshotPathColumn(29))
    }

    @Test fun requestsThePermissionsForTheRunningSdk() {
        assertEquals(listOf("android.permission.READ_EXTERNAL_STORAGE"), RecentScreenshotSource.requiredPermissions(28).toList())
        assertEquals(listOf("android.permission.READ_MEDIA_IMAGES"), RecentScreenshotSource.requiredPermissions(33).toList())
        assertEquals(listOf("android.permission.READ_MEDIA_IMAGES", "android.permission.READ_MEDIA_VISUAL_USER_SELECTED"),
            RecentScreenshotSource.requiredPermissions(35).toList())
    }
}
