// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.clipboard.ClipboardPillGate
import kotlin.test.Test
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class ClipboardPillGateTest {
    private val offerAgeMs = 300_000L

    @Test fun noChipAfterTypingOrConfirmingEvenIfEditorBrieflyLooksEmpty() {
        val gate = ClipboardPillGate()
        gate.opened(restarting = false)
        assertTrue(gate.visible())
        gate.edited() // first key
        assertFalse(gate.visible())
        gate.edited() // Enter, space, live conversion and native candidate click
        assertFalse(gate.visible())
        gate.beginDeletion(hasCandidate = true)
        val deletion = assertNotNull(gate.deletionToCheck(selectionMayBeEmpty = true))
        gate.confirmDeletion(deletion, editorEmpty = false)
        assertFalse(gate.visible())
    }

    @Test fun onlyCompleteDeletionRearms() {
        val gate = ClipboardPillGate()
        gate.opened(restarting = false)
        gate.edited()
        gate.beginDeletion(hasCandidate = true)
        assertNull(gate.deletionToCheck(selectionMayBeEmpty = false))
        val deletion = assertNotNull(gate.deletionToCheck(selectionMayBeEmpty = true))
        gate.confirmDeletion(deletion, editorEmpty = false)
        assertFalse(gate.visible())
        gate.confirmDeletion(deletion, editorEmpty = true)
        assertTrue(gate.visible())
        gate.edited() // paste the chip
        assertFalse(gate.visible())
    }

    @Test fun offerExpiresExactlyFiveMinutesAfterCopy() {
        val gate = ClipboardPillGate()
        gate.opened(restarting = false)
        assertTrue(gate.canOffer(1L, 1_000L, 1_000L, offerAgeMs))
        assertTrue(gate.canOffer(1L, 1_000L, 300_999L, offerAgeMs))
        assertFalse(gate.canOffer(1L, 1_000L, 301_000L, offerAgeMs))
        assertFalse(gate.canOffer(1L, 1_000L, 999L, offerAgeMs)) // Future timestamp
    }

    @Test fun successfulPasteHidesThatCopyEvenWhenEditorIsClearedOrReopened() {
        val gate = ClipboardPillGate()
        gate.opened(restarting = false)
        assertTrue(gate.canOffer(14L, 2_000L, 3_000L, offerAgeMs))
        val token = gate.pasted(14L, 2_000L)
        gate.beginDeletion(gate.hasCandidate(14L, 2_000L, 4_000L, offerAgeMs))
        assertNull(gate.deletionToCheck(selectionMayBeEmpty = true))
        assertFalse(gate.canOffer(14L, 2_000L, 4_000L, offerAgeMs))
        gate.closed()
        gate.opened(restarting = false)
        assertFalse(gate.canOffer(14L, 2_000L, 5_000L, offerAgeMs))

        // Persisted token survives service recreation, without persisting text.
        val restored = ClipboardPillGate()
        restored.restoreConsumedCopyToken(token)
        restored.opened(restarting = false)
        assertFalse(restored.canOffer(14L, 2_000L, 5_000L, offerAgeMs))
        assertTrue(restored.canOffer(14L, 3_000L, 5_000L, offerAgeMs)) // Recopied same text
        assertTrue(restored.canOffer(15L, 3_000L, 5_000L, offerAgeMs)) // Different copy
    }

    @Test fun newCopyCannotBypassTheExistingEditorEmptyRule() {
        val gate = ClipboardPillGate()
        gate.opened(restarting = false)
        gate.edited()
        assertFalse(gate.canOffer(16L, 5_000L, 5_001L, offerAgeMs))
        gate.beginDeletion(hasCandidate = true)
        gate.confirmDeletion(assertNotNull(gate.deletionToCheck(selectionMayBeEmpty = true)), editorEmpty = true)
        assertTrue(gate.canOffer(16L, 5_000L, 5_002L, offerAgeMs))
    }

    @Test fun restartDoesNotTreatAnAlreadyTypedEditorAsFresh() {
        val gate = ClipboardPillGate()
        gate.opened(restarting = false)
        gate.edited()
        gate.opened(restarting = true)
        assertFalse(gate.visible())
        gate.closed()
        gate.opened(restarting = false)
        assertTrue(gate.visible())
    }

    @Test fun windowShownRearmsOnlyWhenAnEmptyEditorActuallyBecomesVisible() {
        val gate = ClipboardPillGate()
        gate.closed()
        gate.windowShown(activatedView = true) { false }
        assertFalse(gate.visible())
        gate.windowShown(activatedView = true) { true }
        assertTrue(gate.visible())
    }

    @Test fun aDuplicateWindowShownAfterTypingDoesNotRearmOrReadTheEditor() {
        val gate = ClipboardPillGate()
        gate.opened(restarting = false)
        gate.edited()
        gate.windowShown(activatedView = false) { error("表示中の重複通知で入力欄を読まない") }
        assertFalse(gate.visible())
    }

    @Test fun deleteOnlyProbesWithACandidateAndDiscardsResultsAfterTypingOrLeaving() {
        val gate = ClipboardPillGate()
        gate.beginDeletion(hasCandidate = false)
        assertNull(gate.deletionToCheck(selectionMayBeEmpty = true))
        gate.beginDeletion(hasCandidate = true)
        val beforeTyping = assertNotNull(gate.deletionToCheck(selectionMayBeEmpty = true))
        gate.edited()
        assertFalse(gate.confirmDeletion(beforeTyping, editorEmpty = true))
        gate.beginDeletion(hasCandidate = true)
        val beforeLeaving = assertNotNull(gate.deletionToCheck(selectionMayBeEmpty = true))
        gate.closed()
        assertFalse(gate.confirmDeletion(beforeLeaving, editorEmpty = true))
        gate.beginDeletion(hasCandidate = true)
        val beforeRevocation = assertNotNull(gate.deletionToCheck(selectionMayBeEmpty = true))
        gate.cancelDeletion()
        assertFalse(gate.confirmDeletion(beforeRevocation, editorEmpty = true))
    }
}
