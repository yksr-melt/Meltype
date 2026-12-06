// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import android.Manifest
import android.app.AppOpsManager
import app.meltype.keyboard.clipboard.CLIPBOARD_LIST_TOP_MARGIN_DP
import app.meltype.keyboard.clipboard.ClipboardAccessState
import app.meltype.keyboard.clipboard.ClipboardHistoryCache
import app.meltype.keyboard.clipboard.ClipboardPanelDisplayState
import app.meltype.keyboard.clipboard.ClipboardPanelMode
import app.meltype.keyboard.clipboard.ClipboardPanelUpdate
import app.meltype.keyboard.clipboard.ClipboardThumbnailSlot
import app.meltype.keyboard.clipboard.clipboardCardHeightPx
import app.meltype.keyboard.clipboard.clipboardThumbnailInRange
import app.meltype.keyboard.clipboard.isClipboardAppOpAllowed
import app.meltype.keyboard.clipboard.HistoryClip
import app.meltype.keyboard.clipboard.PERMISSION_BUTTON_MIN_HEIGHT_DP
import app.meltype.keyboard.clipboard.PLACEHOLDER_CARD_COUNT
import app.meltype.keyboard.clipboard.RecentScreenshotSource
import app.meltype.keyboard.clipboard.clipboardListTopMarginPx
import app.meltype.keyboard.clipboard.computeClipboardPillGeometry
import app.meltype.keyboard.clipboard.computeImageSampleSize
import app.meltype.keyboard.clipboard.resolveClipboardAccessState
import app.meltype.keyboard.clipboard.shouldLaunchPhotoPermissionDialog
import app.meltype.keyboard.view.KeyboardHeights
import kotlin.test.Test
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class ClipboardHistoryCacheTest {
    private fun clip(id: Long, text: String, sourcePackage: String? = null) = HistoryClip(
        id = id,
        kind = "text",
        text = text,
        html = null,
        mime = "text/plain",
        fileName = null,
        storedName = null,
        createdAt = 1_700_000_000_000L + id,
        sourcePackage = sourcePackage,
    )

    private fun ClipboardHistoryCache<*>.testSnapshot() =
        snapshot(nowMs = 1_700_000_000_010L, retentionMs = 1000)

    @Test fun cacheStartsEmptyAndStoresDefensiveSnapshot() {
        val cache = ClipboardHistoryCache<Unit>()
        assertNull(cache.testSnapshot())

        val source = mutableListOf(clip(1, "hello", "com.android.chrome"))
        cache.replace(source)
        source.add(clip(2, "mutated"))

        assertEquals(listOf(clip(1, "hello", "com.android.chrome")), cache.testSnapshot())
    }

    @Test fun panelDisplayStateHandlesLoadingImmediateCacheAndSwrDiff() {
        val state = ClipboardPanelDisplayState()

        // 起動直後の未到達時だけ読み込み表示を出し、重複通知では再構築しない。
        assertEquals(ClipboardPanelUpdate.SHOW_LOADING, state.transition(null))
        assertEquals(ClipboardPanelUpdate.NO_CHANGE, state.transition(null))

        val initial = listOf(clip(1, "first", "com.example.browser"))
        assertEquals(ClipboardPanelUpdate.REBUILD, state.transition(initial))

        // 閉じても破棄せず再オープン・SWR 同一結果時は相対時刻のみ更新する。
        assertEquals(ClipboardPanelUpdate.REFRESH_TIME_ONLY, state.transition(initial.toList()))

        // 外部編集やコピー元変更を SWR が検知したら再構築する。
        val edited = listOf(clip(1, "first (edited)", "com.example.browser"))
        assertEquals(ClipboardPanelUpdate.REBUILD, state.transition(edited))

        // 空結果を受け取って初めて空表示へ遷移する。
        assertEquals(ClipboardPanelUpdate.REBUILD, state.transition(emptyList()))
        assertEquals(ClipboardPanelUpdate.REFRESH_TIME_ONLY, state.transition(emptyList()))
    }

    @Test fun recreatedPanelRebuildsImmediatelyFromWarmCache() {
        val cache = ClipboardHistoryCache<Unit>()
        val items = listOf(clip(1, "cached"))
        cache.replace(items)

        // テーマ切替などで View を作り直した直後でも、キャッシュがあれば初回から REBUILD できる。
        val freshPanel = ClipboardPanelDisplayState()
        assertEquals(ClipboardPanelUpdate.REBUILD, freshPanel.transition(cache.testSnapshot()))
        assertEquals(items, freshPanel.clips)
    }

    @Test fun imageSampleSizeBoundsDimensionsToPowerOfTwo() {
        assertEquals(1, computeImageSampleSize(800, 400))
        assertEquals(2, computeImageSampleSize(1200, 600))
        assertEquals(4, computeImageSampleSize(1600, 900))
        assertEquals(4, computeImageSampleSize(3200, 1600))
        assertEquals(1, computeImageSampleSize(0, 0))
    }

    @Test fun listTopMarginIsCompactAcrossDensitiesAndOrientations() {
        assertTrue(CLIPBOARD_LIST_TOP_MARGIN_DP in 4..6)
        assertEquals(5, clipboardListTopMarginPx(1.0f))
        assertEquals(13, clipboardListTopMarginPx(2.625f))
        assertEquals(15, clipboardListTopMarginPx(3.0f))

        val portrait = KeyboardHeights.forViewport(411f, 914f)
        val landscape = KeyboardHeights.forViewport(914f, 411f)
        assertTrue(CLIPBOARD_LIST_TOP_MARGIN_DP < portrait.topDp)
        assertTrue(CLIPBOARD_LIST_TOP_MARGIN_DP < landscape.topDp)
    }

    @Test fun permissionRequiredModeTransitionsCleanlyToLoadingAndReady() {
        val state = ClipboardPanelDisplayState()

        assertEquals(ClipboardPanelUpdate.SHOW_PERMISSION_REQUIRED, state.transition(null, permissionRequired = true))
        assertEquals(ClipboardPanelMode.PERMISSION_REQUIRED, state.mode)
        assertEquals(ClipboardPanelUpdate.NO_CHANGE, state.transition(null, permissionRequired = true))

        // 許可直後にキャッシュ未到達ならカード枠の読込み表示へ切り替わる。
        assertEquals(ClipboardPanelUpdate.SHOW_LOADING, state.transition(null, permissionRequired = false))
        assertEquals(ClipboardPanelMode.LOADING, state.mode)

        // 履歴取得完了後は通常一覧へ遷移する。
        val items = listOf(clip(1, "restored", "com.android.chrome"))
        assertEquals(ClipboardPanelUpdate.REBUILD, state.transition(items, permissionRequired = false))
        assertEquals(ClipboardPanelMode.READY, state.mode)
        assertEquals(ClipboardPanelUpdate.REFRESH_TIME_ONLY, state.transition(items, permissionRequired = false))

        // 途中で権限が外れた場合は再び未許可プレースホルダーへ遷移する。
        assertEquals(ClipboardPanelUpdate.SHOW_PERMISSION_REQUIRED, state.transition(null, permissionRequired = true))
        assertEquals(ClipboardPanelMode.PERMISSION_REQUIRED, state.mode)
    }

    @Test fun accessStateResolutionCoversAppToggleAndOsDenial() {
        assertEquals(ClipboardAccessState.ALLOWED, resolveClipboardAccessState(appEnabled = true, osAllowed = true, securityExceptionObserved = false))
        assertEquals(ClipboardAccessState.APP_DISABLED, resolveClipboardAccessState(appEnabled = false, osAllowed = true, securityExceptionObserved = false))
        assertEquals(ClipboardAccessState.APP_DISABLED, resolveClipboardAccessState(appEnabled = false, osAllowed = false, securityExceptionObserved = true))
        assertEquals(ClipboardAccessState.OS_DENIED, resolveClipboardAccessState(appEnabled = true, osAllowed = false, securityExceptionObserved = false))
        assertEquals(ClipboardAccessState.OS_DENIED, resolveClipboardAccessState(appEnabled = true, osAllowed = true, securityExceptionObserved = true))

        assertTrue(PLACEHOLDER_CARD_COUNT in 2..3)
        assertTrue(PERMISSION_BUTTON_MIN_HEIGHT_DP >= 44)
    }

    @Test fun clipboardAppOpsChecksLegacyDevicesAndHandlesUnavailableChecks() {
        for (api in 26..28) {
            assertFalse(isClipboardAppOpAllowed(api, { AppOpsManager.MODE_IGNORED }, { error("not available") }))
            assertFalse(isClipboardAppOpAllowed(api, { AppOpsManager.MODE_ERRORED }, { error("not available") }))
            assertFalse(isClipboardAppOpAllowed(api, { AppOpsManager.MODE_DEFAULT }, { error("not available") }))
            assertTrue(isClipboardAppOpAllowed(api, { AppOpsManager.MODE_ALLOWED }, { error("not available") }))
            assertTrue(isClipboardAppOpAllowed(api, { throw IllegalArgumentException() }, { error("not available") }))
            assertTrue(isClipboardAppOpAllowed(api, { throw SecurityException() }, { error("not available") }))
            assertFalse(isClipboardAppOpAllowed(api, { throw IllegalArgumentException() }, { error("not available") },
                legacyNumericCheck = { AppOpsManager.MODE_IGNORED }))
            assertTrue(isClipboardAppOpAllowed(api, { throw IllegalArgumentException() }, { error("not available") },
                legacyNumericCheck = { throw NoSuchMethodException() }))
        }
        assertFalse(isClipboardAppOpAllowed(29, { error("legacy path") }, { AppOpsManager.MODE_IGNORED }))
    }

    @Test fun imageSlotsLoadInsideMarginAndReleaseWhenScrolledOutOrClosed() {
        var shown: String? = null
        val slot = ClipboardThumbnailSlot<String> { shown = it }
        val callbacks = mutableListOf<(String?) -> Unit>()
        val requests = mutableListOf<ClipboardThumbnailSlot.Request>()
        fun update(top: Int) = slot.update(clipboardThumbnailInRange(top, top + 100, 100, 200, 40)) { request, ready ->
            requests += request
            callbacks += ready
        }

        update(400)
        assertTrue(callbacks.isEmpty())
        update(325)
        update(320)
        assertEquals(1, callbacks.size)
        callbacks[0]("image")
        assertEquals("image", shown)
        update(400)
        assertFalse(requests[0].active)
        assertNull(shown)

        update(150)
        slot.release()
        assertFalse(requests[1].active)
        callbacks[1]("late decode")
        assertNull(shown)

        update(150)
        callbacks[2]("reopened")
        assertEquals("reopened", shown)
    }

    @Test fun imageAndLinkPlaceholderHeightsMatchTheirFixedCardSize() {
        assertEquals(191, clipboardCardHeightPx("image", 1f, textHeightPx = 14))
        assertEquals(145, clipboardCardHeightPx("link", 1f, textHeightPx = 14))
        assertEquals(93, clipboardCardHeightPx("text", 1f, textHeightPx = 14))
        assertEquals(94, clipboardCardHeightPx("file", 1f, textHeightPx = 14))
        assertEquals(clipboardCardHeightPx("image", 2.625f, 0), clipboardCardHeightPx("image", 2.625f, 50))
    }

    @Test fun photoPermissionPromptMatchesAndroidSdkAndGrantState() {
        assertTrue(shouldLaunchPhotoPermissionDialog(hasFullImageAccess = false))
        assertFalse(shouldLaunchPhotoPermissionDialog(hasFullImageAccess = true))

        assertContentEquals(
            arrayOf(Manifest.permission.READ_MEDIA_IMAGES, Manifest.permission.READ_MEDIA_VISUAL_USER_SELECTED),
            RecentScreenshotSource.requiredPermissions(35),
        )
        assertContentEquals(
            arrayOf(Manifest.permission.READ_MEDIA_IMAGES),
            RecentScreenshotSource.requiredPermissions(33),
        )
        assertContentEquals(
            arrayOf(Manifest.permission.READ_EXTERNAL_STORAGE),
            RecentScreenshotSource.requiredPermissions(32),
        )
    }

    @Test fun clipboardPillGeometryFormsTruePillAndStaysWithinCandidateBarWidth() {
        val density = 2.625f
        val portrait = computeClipboardPillGeometry(availableWidthPx = 858, availableHeightPx = 142, density = density)
        assertEquals(95, portrait.heightPx)
        assertEquals(portrait.heightPx / 2f, portrait.cornerRadiusPx)
        assertTrue(portrait.maxWidthPx <= 858)

        // 狭い画面幅でも履歴ボタン手前の利用可能幅を超えない。
        val narrow = computeClipboardPillGeometry(availableWidthPx = 500, availableHeightPx = 142, density = density)
        assertEquals(500, narrow.maxWidthPx)
        assertEquals(narrow.heightPx / 2f, narrow.cornerRadiusPx)

        // 横向きの低い候補バーでは利用可能な高さに収めつつ完全なピル角丸を保つ。
        val landscape = computeClipboardPillGeometry(availableWidthPx = 1800, availableHeightPx = 68, density = density)
        assertEquals(68, landscape.heightPx)
        assertEquals(34f, landscape.cornerRadiusPx)
    }
}
