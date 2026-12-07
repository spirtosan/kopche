package dev.kopche.deck.state

import dev.kopche.deck.protocol.LayoutProfile

/**
 * M28: swiping left/right goes through the pages of a tab and on into the next tab shown at the top (and back from a
 * tab's first page to the previous tab's last page). The deck's pager runs over one long row of [Slot]s: every page
 * of every shown tab, in the order of the tabs at the top. With swiping between tabs off, the row is only the open
 * tab's pages (as before M28).
 */
object SwipeTabs {
    data class Slot(val profile: LayoutProfile, val page: Int) {
        val key: String get() = "${profile.id}/${profile.pages.getOrNull(page)?.id ?: page}"
    }

    fun slots(tabs: List<LayoutProfile>): List<Slot> =
        tabs.flatMap { p -> (0 until p.pages.size.coerceAtLeast(1)).map { Slot(p, it) } }

    /** The slot for a tab and page (page out of range = its last page); 0 when the tab is not in the row. */
    fun indexOf(slots: List<Slot>, profileId: String?, page: Int): Int {
        val first = slots.indexOfFirst { it.profile.id == profileId }
        if (first < 0) return 0
        val count = slots.count { it.profile.id == profileId }
        return first + page.coerceIn(0, count - 1)
    }
}
