package dev.kopche.deck

import dev.kopche.deck.protocol.LayoutPage
import dev.kopche.deck.protocol.LayoutProfile
import dev.kopche.deck.state.SwipeTabs
import org.junit.Assert.assertEquals
import org.junit.Test

/** M28: one row of pages through the tabs at the top. */
class SwipeTabsTest {
    private fun tab(id: String, pages: Int, kind: String? = null) =
        LayoutProfile(id, id, (1..pages).map { LayoutPage("p$it", emptyList()) }, kind = kind)

    private val work = tab("work", 2)
    private val chat = tab("chat", 1, "chat")
    private val stream = tab("stream", 3)

    @Test
    fun pages_of_all_tabs_in_tab_order() {
        val slots = SwipeTabs.slots(listOf(work, chat, stream))
        assertEquals(listOf("work/p1", "work/p2", "chat/p1", "stream/p1", "stream/p2", "stream/p3"), slots.map { it.key })
    }

    @Test
    fun where_a_tab_and_page_is() {
        val slots = SwipeTabs.slots(listOf(work, chat, stream))
        assertEquals(0, SwipeTabs.indexOf(slots, "work", 0))
        assertEquals(1, SwipeTabs.indexOf(slots, "work", 1))
        assertEquals(2, SwipeTabs.indexOf(slots, "chat", 0))
        assertEquals(4, SwipeTabs.indexOf(slots, "stream", 1))
        assertEquals(5, SwipeTabs.indexOf(slots, "stream", 9)) // a page that went away: the tab's last page
        assertEquals(0, SwipeTabs.indexOf(slots, "gone", 0))
    }

    @Test
    fun swiping_off_keeps_only_the_open_tab() {
        val slots = SwipeTabs.slots(listOf(stream))
        assertEquals(3, slots.size)
        assertEquals(2, SwipeTabs.indexOf(slots, "stream", 2))
    }
}
