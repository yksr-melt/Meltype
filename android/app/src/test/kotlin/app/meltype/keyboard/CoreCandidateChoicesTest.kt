// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.core.CoreCandidateChoices
import app.meltype.keyboard.core.CoreChoice
import app.meltype.keyboard.core.ImeCandidates
import app.meltype.keyboard.core.ImeView
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class CoreCandidateChoicesTest {
    @Test fun preservesTheListAndIndexOfEveryDisplayedChoiceAndTheRevisionOfTypingChoices() {
        val view = ImeView(
            text = "今日は雨",
            converting = false,
            candidates = ImeCandidates(listOf("今日は雨です"), selected = -1),
            typingCandidates = listOf("雨", "", "飴"),
            revision = 42,
        )

        val (choices, selected) = CoreCandidateChoices.fromView(view)
        assertEquals(
            listOf(
                CoreChoice("今日は雨です", 0),
                CoreChoice("雨", 0, fromTyping = true, viewRevision = 42),
                CoreChoice("飴", 2, fromTyping = true, viewRevision = 42),
            ),
            choices,
        )
        assertNull(selected)
    }
}
