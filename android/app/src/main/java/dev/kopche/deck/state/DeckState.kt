package dev.kopche.deck.state

import dev.kopche.deck.protocol.ActionError
import dev.kopche.deck.protocol.ActionStatus
import dev.kopche.deck.protocol.KeyState
import dev.kopche.deck.protocol.Layout
import dev.kopche.deck.protocol.LayoutKey
import dev.kopche.deck.protocol.LayoutProfile
import dev.kopche.deck.protocol.Navigate
import dev.kopche.deck.protocol.StateSnapshot
import dev.kopche.deck.protocol.StateUpdate

enum class Conn { IDLE, CONNECTING, CONNECTED, DISCONNECTED, REJECTED }

data class ConnectionInfo(
    val state: Conn = Conn.IDLE,
    val host: String = "",
    val agentName: String? = null,
    val agentVersion: String? = null,
    val transport: String = "wifi",
    val rttMs: Long? = null,
    val rejectReason: String? = null,
)

/** A press waiting for the agent. [sentAt] is elapsed-realtime ms. */
/**
 * A press waiting for its result. While a multi-step recipe runs, [step]/[steps]/[text] carry its progress and
 * [heardAt] is refreshed by every status, so long recipes (a 60 s countdown) don't expire.
 */
data class Pending(
    val pressId: String,
    val sentAt: Long,
    val acked: Boolean = false,
    val slow: Boolean = false,
    val step: Int? = null,
    val steps: Int? = null,
    val text: String? = null,
    val heardAt: Long = sentAt,
)

/** Short-lived error shown on a key and as a toast. */
data class KeyError(val keyId: String, val error: ActionError, val until: Long)

data class Location(val profileId: String, val pageIndex: Int = 0, val folderId: String? = null)

/**
 * Everything the deck UI needs. Built only from what the agent sends (truth rule):
 * the deck never changes a key's look by itself.
 */
data class DeckState(
    val connection: ConnectionInfo = ConnectionInfo(),
    val layout: Layout? = null,
    val keys: Map<String, KeyState> = emptyMap(),
    val seq: Long = -1,
    val needsResync: Boolean = false,
    val pending: Map<String, Pending> = emptyMap(), // by keyId
    val errors: Map<String, KeyError> = emptyMap(), // by keyId
    val location: Location? = null,
    /** Whether this deck follows the app in front on the PC (from the snapshot; the PC keeps the setting). */
    val autoProfile: Boolean? = null,
    /** When the app leaves the front: true = back to the first tab, false = stay. */
    val autoProfileBack: Boolean? = null,
) {
    val live: Boolean get() = connection.state == Conn.CONNECTED && layout != null && seq >= 0

    val profile: LayoutProfile?
        get() = layout?.profiles?.firstOrNull { it.id == location?.profileId } ?: layout?.profiles?.firstOrNull()

    /** Keys currently on screen (folder or page). */
    val visibleKeys: List<LayoutKey>
        get() {
            val p = profile ?: return emptyList()
            val loc = location
            if (loc?.folderId != null) return p.folders?.firstOrNull { it.id == loc.folderId }?.keys.orEmpty()
            return p.pages.getOrNull(loc?.pageIndex ?: 0)?.keys.orEmpty()
        }

    fun lookOf(keyId: String): String = keys[keyId]?.look ?: "off"
}

/** Pure state transitions. Time is passed in so tests are deterministic. */
object DeckReducer {
    const val PENDING_SLOW_MS = 2_000L
    const val PENDING_EXPIRE_MS = 10_000L
    const val ERROR_SHOW_MS = 3_000L

    fun connecting(s: DeckState, host: String, transport: String) =
        s.copy(connection = s.connection.copy(state = Conn.CONNECTING, host = host, transport = transport, rejectReason = null))

    fun connected(s: DeckState, agentName: String, agentVersion: String) =
        s.copy(connection = s.connection.copy(state = Conn.CONNECTED, agentName = agentName, agentVersion = agentVersion))

    /** On disconnect everything the agent told us becomes untrusted: drop state and pending marks. */
    fun disconnected(s: DeckState, rejected: String? = null) = s.copy(
        connection = s.connection.copy(state = if (rejected != null) Conn.REJECTED else Conn.DISCONNECTED, rejectReason = rejected, rttMs = null),
        keys = emptyMap(),
        seq = -1,
        pending = emptyMap(),
        needsResync = false,
    )

    fun layout(s: DeckState, layout: Layout): DeckState {
        // Keep the user's place if it still exists, otherwise go to the agent's active location.
        val keep = s.location?.takeIf { loc -> layout.profiles.any { it.id == loc.profileId } }
        val loc = keep?.let { k ->
            val p = layout.profiles.first { it.id == k.profileId }
            k.copy(
                pageIndex = k.pageIndex.coerceIn(0, (p.pages.size - 1).coerceAtLeast(0)),
                folderId = k.folderId?.takeIf { f -> p.folders?.any { it.id == f } == true },
            )
        } ?: Location(layout.active.profileId, pageIndexOf(layout, layout.active.profileId, layout.active.pageId))
        return s.copy(layout = layout, location = loc)
    }

    fun snapshot(s: DeckState, m: StateSnapshot) =
        s.copy(keys = m.keys, seq = m.seq, needsResync = false, autoProfile = m.agent?.profileAuto ?: s.autoProfile, autoProfileBack = m.agent?.profileAutoBack ?: s.autoProfileBack)

    /** Applies an update only if it is the next one; otherwise flags a resync (docs/protocol.md §4). */
    fun update(s: DeckState, m: StateUpdate): DeckState {
        if (s.seq < 0 || m.seq <= s.seq) return s // stale or before first snapshot
        if (m.seq != s.seq + 1) return s.copy(needsResync = true)
        val keys = s.keys.toMutableMap()
        m.keys?.forEach { (id, st) -> if (st == null) keys.remove(id) else keys[id] = st }
        return s.copy(keys = keys, seq = m.seq)
    }

    fun pressSent(s: DeckState, keyId: String, pressId: String, now: Long) =
        s.copy(pending = s.pending + (keyId to Pending(pressId, now)), errors = s.errors - keyId)

    fun status(s: DeckState, m: ActionStatus, now: Long): DeckState {
        val p = s.pending[m.keyId]
        val mine = p?.pressId == m.pressId
        return when (m.status) {
            "pending" -> if (mine) s.copy(pending = s.pending + (m.keyId to p!!.copy(acked = true, slow = false, heardAt = now))) else s
            "running" -> if (mine) s.copy(
                pending = s.pending + (m.keyId to p!!.copy(acked = true, slow = false, step = m.step, steps = m.steps, text = m.text, heardAt = now)),
            ) else s
            "done", "cancelled" -> if (mine) s.copy(pending = s.pending - m.keyId) else s
            "error" -> s.copy(
                pending = if (mine) s.pending - m.keyId else s.pending,
                errors = s.errors + (m.keyId to KeyError(m.keyId, m.error ?: ActionError("internal", "error"), now + ERROR_SHOW_MS)),
            )
            else -> s
        }
    }

    /** Called periodically: marks slow presses and drops expired pending marks and errors. */
    fun tick(s: DeckState, now: Long): DeckState {
        var changed = false
        val pending = s.pending.mapNotNull { (k, p) ->
            when {
                now - p.heardAt > PENDING_EXPIRE_MS -> { changed = true; null }
                !p.acked && !p.slow && now - p.sentAt > PENDING_SLOW_MS -> { changed = true; k to p.copy(slow = true) }
                else -> k to p
            }
        }.toMap()
        val errors = s.errors.filterValues { it.until > now }
        if (errors.size != s.errors.size) changed = true
        return if (changed) s.copy(pending = pending, errors = errors) else s
    }

    fun navigate(s: DeckState, m: Navigate): DeckState {
        val layout = s.layout ?: return s
        if (layout.profiles.none { it.id == m.profileId }) return s
        return s.copy(location = Location(m.profileId, m.pageId?.let { pageIndexOf(layout, m.profileId, it) } ?: 0, m.folderId))
    }

    fun selectProfile(s: DeckState, profileId: String) = s.copy(location = Location(profileId))
    fun selectPage(s: DeckState, index: Int) = s.location?.let { s.copy(location = it.copy(pageIndex = index, folderId = null)) } ?: s
    fun openFolder(s: DeckState, folderId: String) = s.location?.let { s.copy(location = it.copy(folderId = folderId)) } ?: s
    fun closeFolder(s: DeckState) = s.location?.let { s.copy(location = it.copy(folderId = null)) } ?: s

    private fun pageIndexOf(layout: Layout, profileId: String, pageId: String): Int =
        layout.profiles.firstOrNull { it.id == profileId }?.pages?.indexOfFirst { it.id == pageId }?.coerceAtLeast(0) ?: 0
}
