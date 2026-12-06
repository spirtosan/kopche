package dev.kopche.deck.state

import dev.kopche.deck.protocol.LayoutProfile

/**
 * How many tabs fit at the top (M27). An upright phone keeps 3; a phone turned sideways or a tablet shows more, up to 6.
 * The top bar also holds the USB / Wi-Fi label and the settings gear (about 150 dp); a tab needs about 130 dp.
 */
object TabLimit {
    const val MIN = 3
    const val MAX = 6

    fun max(widthDp: Int): Int = ((widthDp - 150) / 130).coerceIn(MIN, MAX)

    /** The ids chosen for this screen, or the first ones when none were chosen. */
    fun chosen(all: List<LayoutProfile>, shown: List<String>?, max: Int): List<String> =
        shown?.filter { id -> all.any { it.id == id } }?.takeIf { it.isNotEmpty() } ?: all.take(max).map { it.id }

    /**
     * The tabs drawn now: the chosen ones that fit this width (in the layout's order), plus the open tab when a key or
     * the app in front opened a hidden one.
     */
    fun visible(all: List<LayoutProfile>, shown: List<String>?, current: LayoutProfile?, max: Int): List<LayoutProfile> {
        val ids = chosen(all, shown, max)
        val tabs = all.filter { it.id in ids }.take(max)
        return if (current != null && current !in tabs) tabs + current else tabs
    }
}
