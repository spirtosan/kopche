package dev.kopche.deck.state

import kotlin.math.abs

/**
 * M31: full screen in one move — the decision rules of the up/down swipe on the keys, kept apart from the touch code
 * so they can be tested. Sizes are in pixels; the caller converts dp.
 *
 * - The swipe must start in the middle part of the key area ([edgeShare] of its height is left out at the top and
 *   the bottom): near the edges Android takes the swipe for its own bars.
 * - It becomes a vertical swipe once the finger moved [slop] up or down and clearly more than sideways; a sideways
 *   move first leaves the touch to the tab / page swipe.
 * - It switches once the finger travelled [distance] up (full screen on) or down (off).
 */
object FullScreenSwipe {
    const val EDGE_SHARE = 0.2f

    fun startsInMiddle(y: Float, height: Float, edgeShare: Float = EDGE_SHARE): Boolean =
        height > 0 && y >= height * edgeShare && y <= height * (1 - edgeShare)

    enum class Claim { UNDECIDED, VERTICAL, NOT_MINE }

    /** What a move of ([dx], [dy]) from the touch start means so far. */
    fun claim(dx: Float, dy: Float, slop: Float): Claim = when {
        abs(dx) > slop && abs(dx) >= abs(dy) -> Claim.NOT_MINE
        abs(dy) > slop && abs(dy) > abs(dx) * 1.5f -> Claim.VERTICAL
        abs(dx) > slop -> Claim.NOT_MINE // diagonal: not clearly up or down
        else -> Claim.UNDECIDED
    }

    /** The full-screen state wanted after a vertical swipe of [dy] (up is negative), or null = not far enough yet. */
    fun result(dy: Float, distance: Float): Boolean? = when {
        dy <= -distance -> true
        dy >= distance -> false
        else -> null
    }
}
