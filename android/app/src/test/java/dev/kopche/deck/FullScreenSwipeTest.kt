package dev.kopche.deck

import dev.kopche.deck.state.FullScreenSwipe
import dev.kopche.deck.state.FullScreenSwipe.Claim
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** M31: swipe up / down on the keys for full screen. */
class FullScreenSwipeTest {
    @Test
    fun starts_only_in_the_middle_part() {
        assertFalse(FullScreenSwipe.startsInMiddle(50f, 1000f)) // near the top edge
        assertTrue(FullScreenSwipe.startsInMiddle(200f, 1000f))
        assertTrue(FullScreenSwipe.startsInMiddle(500f, 1000f))
        assertTrue(FullScreenSwipe.startsInMiddle(800f, 1000f))
        assertFalse(FullScreenSwipe.startsInMiddle(950f, 1000f)) // near the bottom edge
        assertFalse(FullScreenSwipe.startsInMiddle(0f, 0f))
    }

    @Test
    fun small_moves_are_still_a_tap() {
        assertEquals(Claim.UNDECIDED, FullScreenSwipe.claim(3f, -5f, 10f))
    }

    @Test
    fun clearly_up_or_down_is_mine() {
        assertEquals(Claim.VERTICAL, FullScreenSwipe.claim(2f, -20f, 10f))
        assertEquals(Claim.VERTICAL, FullScreenSwipe.claim(-5f, 20f, 10f))
    }

    @Test
    fun sideways_and_diagonal_are_left_to_the_pages() {
        assertEquals(Claim.NOT_MINE, FullScreenSwipe.claim(20f, 3f, 10f))
        assertEquals(Claim.NOT_MINE, FullScreenSwipe.claim(-15f, -15f, 10f))
        assertEquals(Claim.NOT_MINE, FullScreenSwipe.claim(14f, -18f, 10f)) // more up than sideways, but not clearly
    }

    @Test
    fun up_is_on_down_is_off_only_after_the_distance() {
        assertNull(FullScreenSwipe.result(-40f, 100f))
        assertEquals(true, FullScreenSwipe.result(-100f, 100f))
        assertEquals(false, FullScreenSwipe.result(130f, 100f))
    }
}
