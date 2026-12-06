// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.core.ImeCandidates
import app.meltype.keyboard.core.ImeView
import app.meltype.keyboard.input.AnchorRect
import app.meltype.keyboard.input.ColorSwatchRgba
import app.meltype.keyboard.input.computeCandidatePage
import app.meltype.keyboard.input.computeCompositionPopupPlacement
import app.meltype.keyboard.input.resolveAnchorRect
import app.meltype.keyboard.input.resolveTargetDocumentRange
import app.meltype.keyboard.input.stableCompositionAnchor
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class CursorAnchorResolverTest {
    @Test
    fun guideTextCombinesTypedKeysSuggestionAndHintLikeDesktop() {
        val romajiOnly = ImeView(
            text = "きょうは",
            converting = false,
            candidates = null,
            typedKeys = "kyouha",
        )
        assertEquals("kyouha", romajiOnly.guideText())
        assertTrue(romajiOnly.hasPopupContent())

        val combined = ImeView(
            text = "今日は",
            converting = true,
            candidates = ImeCandidates(items = listOf("今日は", "きょうは"), selected = 0),
            typedKeys = "kyouha",
            spellingSuggestion = "perhaps",
            hint = "Enter で確定",
        )
        assertEquals("kyouha　perhaps　Enter で確定", combined.guideText())
        assertTrue(combined.hasPopupContent())

        val empty = ImeView(text = "hello", converting = false, candidates = null)
        assertEquals("", empty.guideText())
        assertFalse(empty.hasPopupContent())
    }

    @Test
    fun decodesColorSwatchRgbaHex() {
        assertEquals(ColorSwatchRgba(0x12, 0xAB, 0x34, 0xFF), ColorSwatchRgba.decode("#12ab34FF"))
        assertEquals(ColorSwatchRgba(0x00, 0x80, 0xFF, 0x80), ColorSwatchRgba.decode("#0080ff80"))
        assertNull(ColorSwatchRgba.decode(null))
        assertNull(ColorSwatchRgba.decode("#123456"))
        assertNull(ColorSwatchRgba.decode("123456789"))
        assertNull(ColorSwatchRgba.decode("#123456ZZ"))
    }

    @Test
    fun candidatePaginationFollowsNineItemPages() {
        val page0 = computeCandidatePage(totalCount = 20, selectedIndex = 3, converting = true)
        assertEquals(0, page0.startIndex)
        assertEquals(9, page0.endExclusive)

        val page1 = computeCandidatePage(totalCount = 20, selectedIndex = 9, converting = true)
        assertEquals(9, page1.startIndex)
        assertEquals(18, page1.endExclusive)

        val lastPage = computeCandidatePage(totalCount = 20, selectedIndex = 19, converting = true)
        assertEquals(18, lastPage.startIndex)
        assertEquals(20, lastPage.endExclusive)

        // 予測候補（未変換）は先頭ページから表示
        val predictions = computeCandidatePage(totalCount = 12, selectedIndex = 10, converting = false)
        assertEquals(0, predictions.startIndex)
        assertEquals(9, predictions.endExclusive)
    }

    @Test
    fun targetDocumentRangeFollowsSelectedClauseWhenConverting() {
        val multiClause = ImeView(
            text = "今日は晴れ",
            converting = true,
            candidates = ImeCandidates(listOf("晴れ", "張れ"), 0),
            clauses = listOf("今日は", "晴れ"),
            selectedClause = 1,
        )
        // composingTextStart = 10 のとき、2 番目の文節「晴れ」は 13..14
        assertEquals(13..14, resolveTargetDocumentRange(multiClause, composingTextStart = 10))

        val unconverted = ImeView(text = "きょうは", converting = false, candidates = null)
        assertEquals(10..13, resolveTargetDocumentRange(unconverted, composingTextStart = 10))
        assertNull(resolveTargetDocumentRange(unconverted, composingTextStart = -1))
    }

    @Test
    fun resolveAnchorRectPrioritizesCharsThenMarkerThenEditorAndSkipsInvalid() {
        val safe = AnchorRect(0f, 100f, 1080f, 2200f)
        val char1 = AnchorRect(120f, 500f, 160f, 560f)
        val char2 = AnchorRect(160f, 505f, 200f, 565f)
        val marker = AnchorRect(200f, 500f, 200f, 560f)
        val editor = AnchorRect(40f, 480f, 1040f, 580f)

        assertEquals(
            AnchorRect(120f, 500f, 200f, 565f),
            resolveAnchorRect(listOf(char1, char2), marker, editor, safe),
        )
        // 文字矩形が空なら挿入カーソル線にフォールバック
        assertEquals(marker, resolveAnchorRect(emptyList(), marker, editor, safe))
        // カーソル線が NaN なら入力欄矩形にフォールバック
        val nanMarker = AnchorRect(Float.NaN, 500f, Float.NaN, 560f)
        assertEquals(editor, resolveAnchorRect(emptyList(), nanMarker, editor, safe))
        // 画面外の矩形は採用しない
        val offscreen = AnchorRect(0f, -200f, 100f, -100f)
        assertNull(resolveAnchorRect(listOf(offscreen), offscreen, offscreen, safe))
    }

    @Test
    fun placementPrefersBelowFlipsAboveNearBottomAndRespectsHysteresis() {
        val safe = AnchorRect(0f, 100f, 1080f, 2200f)

        // 画面上部: 下側余白が十分なので直下へ配置
        val topAnchor = AnchorRect(100f, 300f, 260f, 360f)
        val below = computeCompositionPopupPlacement(
            anchor = topAnchor,
            popupWidth = 400,
            popupHeight = 300,
            safeRect = safe,
            gapPx = 12,
            marginPx = 24,
            referenceBelowHeightPx = 500,
            minimumSideHeightPx = 250,
            lockedAbove = null,
        )
        assertFalse(below.above)
        assertEquals(100, below.left)
        assertEquals(372, below.top)
        assertEquals(300, below.height)

        // 画面下部: 入力中 (1 行 90px) でも基準高 (500px) より下側余白が狭いので最初から直上へ配置し、変換時の上下反転を防ぐ
        val bottomAnchor = AnchorRect(900f, 1950f, 1020f, 2010f)
        val above = computeCompositionPopupPlacement(
            anchor = bottomAnchor,
            popupWidth = 400,
            popupHeight = 90,
            safeRect = safe,
            gapPx = 12,
            marginPx = 24,
            referenceBelowHeightPx = 500,
            minimumSideHeightPx = 250,
            lockedAbove = null,
        )
        assertTrue(above.above)
        // 右端からクランプ (1080 - 24 - 400 = 656)
        assertEquals(656, above.left)
        assertEquals(1950 - 12 - 90, above.top)

        // ヒステリシス: 上側固定中なら候補が伸びても上側を維持
        val expandedAbove = computeCompositionPopupPlacement(
            anchor = bottomAnchor,
            popupWidth = 400,
            popupHeight = 450,
            safeRect = safe,
            gapPx = 12,
            marginPx = 24,
            referenceBelowHeightPx = 500,
            minimumSideHeightPx = 250,
            lockedAbove = above.above,
        )
        assertTrue(expandedAbove.above)
        assertEquals(1950 - 12 - 450, expandedAbove.top)
    }

    @Test
    fun aGrowingCandidateListScrollsInsteadOfJumpingAboveTheText() {
        val safe = AnchorRect(0f, 100f, 1080f, 2200f)
        val below = computeCompositionPopupPlacement(
            anchor = AnchorRect(650f, 1650f, 740f, 1710f),
            popupWidth = 420,
            popupHeight = 750,
            safeRect = safe,
            gapPx = 12,
            marginPx = 24,
            referenceBelowHeightPx = 500,
            minimumSideHeightPx = 250,
            lockedAbove = false,
        )
        assertFalse(below.above)
        assertEquals(636, below.left)
        assertEquals(1722, below.top)
        assertEquals(454, below.height)
    }

    @Test
    fun lateTextUpdateKeepsTheAnchorOnTheSameLineAndFollowsLineMoves() {
        val previous = AnchorRect(300f, 600f, 380f, 640f)
        val markerAtEnd = AnchorRect(440f, 602f, 440f, 642f)
        val newLine = AnchorRect(300f, 710f, 380f, 750f)
        assertEquals(previous, stableCompositionAnchor(previous, markerAtEnd, "きょう", "今日は"))
        assertEquals(newLine, stableCompositionAnchor(previous, newLine, "きょう", "今日は"))
        assertEquals(markerAtEnd, stableCompositionAnchor(previous, markerAtEnd, "今日は", "今日は"))
        assertNull(stableCompositionAnchor(null, null, null, "今日は"))
    }

    @Test
    fun hasPopupContentRejectsEmptyCandidateListWithoutGuide() {
        val emptyCandidates = ImeView(
            text = "きょうは",
            converting = false,
            candidates = ImeCandidates(items = emptyList(), selected = -1),
        )
        assertFalse(emptyCandidates.hasPopupContent())

        val withCandidate = emptyCandidates.copy(
            candidates = ImeCandidates(items = listOf("今日は"), selected = 0),
        )
        assertTrue(withCandidate.hasPopupContent())
    }
}
