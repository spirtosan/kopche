package dev.kopche.deck

import dev.kopche.deck.protocol.LayoutPage
import dev.kopche.deck.protocol.LayoutProfile
import dev.kopche.deck.state.TabLimit
import org.junit.Assert.assertEquals
import org.junit.Test

/** M27: more tabs at the top on wide screens; an upright phone keeps 3. */
class TabLimitTest {
    private val all = (1..7).map { LayoutProfile("t$it", "Tab $it", listOf(LayoutPage("p1", emptyList()))) }

    @Test
    fun an_upright_phone_keeps_three_wide_screens_get_more() {
        assertEquals(3, TabLimit.max(360))
        assertEquals(3, TabLimit.max(411))
        assertEquals(3, TabLimit.max(600))
        assertEquals(5, TabLimit.max(800))
        assertEquals(6, TabLimit.max(1008))
        assertEquals(6, TabLimit.max(2000))
    }

    @Test
    fun nothing_chosen_shows_the_first_ones_that_fit() {
        assertEquals(listOf("t1", "t2", "t3"), TabLimit.visible(all, null, all[0], 3).map { it.id })
        assertEquals(listOf("t1", "t2", "t3", "t4", "t5"), TabLimit.visible(all, null, all[0], 5).map { it.id })
    }

    @Test
    fun five_chosen_sideways_still_fit_as_three_upright_in_layout_order() {
        val shown = listOf("t6", "t1", "t2", "t4", "t5")
        assertEquals(listOf("t1", "t2", "t4"), TabLimit.visible(all, shown, all[0], 3).map { it.id })
        assertEquals(listOf("t1", "t2", "t4", "t5", "t6"), TabLimit.visible(all, shown, all[0], 6).map { it.id })
    }

    @Test
    fun a_hidden_tab_opened_by_a_key_shows_as_an_extra_one() {
        assertEquals(listOf("t1", "t2", "t3", "t7"), TabLimit.visible(all, null, all[6], 3).map { it.id })
    }

    @Test
    fun unknown_ids_are_ignored() {
        assertEquals(listOf("t2"), TabLimit.visible(all, listOf("gone", "t2"), all[1], 3).map { it.id })
        assertEquals(listOf("t1", "t2", "t3"), TabLimit.visible(all, listOf("gone"), all[0], 3).map { it.id })
    }
}
