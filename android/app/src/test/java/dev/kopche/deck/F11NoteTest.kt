package dev.kopche.deck

import dev.kopche.deck.ui.usesF11
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** The key form warns about F11: games take it for full screen even with Ctrl/Shift held. */
class F11NoteTest {
    @Test
    fun f11_in_any_combination_is_noticed() {
        assertTrue(usesF11("F11"))
        assertTrue(usesF11("Ctrl+Shift+F11"))
        assertTrue(usesF11("ctrl + f11"))
    }

    @Test
    fun other_keys_are_not() {
        assertFalse(usesF11(""))
        assertFalse(usesF11("Ctrl+Shift+F9"))
        assertFalse(usesF11("F1"))
        assertFalse(usesF11("F110"))
    }
}
