package dev.kopche.deck.state

import dev.kopche.deck.protocol.ActionError
import dev.kopche.deck.protocol.ActionStatus
import dev.kopche.deck.protocol.Codec
import dev.kopche.deck.protocol.KeyState
import dev.kopche.deck.protocol.Layout
import dev.kopche.deck.protocol.Navigate
import dev.kopche.deck.protocol.Schemas
import dev.kopche.deck.protocol.StateSnapshot
import dev.kopche.deck.protocol.StateUpdate
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class DeckReducerTest {
    private val layout = Codec.decode(File(Schemas.dir, "examples/layout.json").readText()) as Layout

    private fun live(): DeckState {
        var s = DeckReducer.connecting(DeckState(), "127.0.0.1", "usb")
        s = DeckReducer.connected(s, "PC", "0.1.0")
        s = DeckReducer.layout(s, layout)
        return DeckReducer.snapshot(s, StateSnapshot(10, mapOf("mic" to KeyState(look = "off")), emptyMap()))
    }

    @Test
    fun becomes_live_only_with_connection_layout_and_snapshot() {
        var s = DeckReducer.connected(DeckState(), "PC", "0.1.0")
        assertFalse(s.live)
        s = DeckReducer.layout(s, layout)
        assertFalse(s.live)
        s = DeckReducer.snapshot(s, StateSnapshot(0, emptyMap(), emptyMap()))
        assertTrue(s.live)
        assertEquals("work", s.location!!.profileId)
        assertEquals(4, s.visibleKeys.size) // mic, work mode, cough (hold), apps folder
    }

    @Test
    fun update_applies_only_the_next_seq() {
        val s = live()
        val next = DeckReducer.update(s, StateUpdate(11, mapOf("mic" to KeyState(look = "on"))))
        assertEquals("on", next.lookOf("mic"))
        assertEquals(11, next.seq)

        val stale = DeckReducer.update(next, StateUpdate(11, mapOf("mic" to KeyState(look = "off"))))
        assertEquals("on", stale.lookOf("mic"))

        val gap = DeckReducer.update(next, StateUpdate(13, mapOf("mic" to KeyState(look = "off"))))
        assertEquals("on", gap.lookOf("mic"))
        assertTrue(gap.needsResync)
    }

    @Test
    fun null_in_update_removes_the_key_state() {
        val s = DeckReducer.update(live(), StateUpdate(11, mapOf("mic" to null)))
        assertNull(s.keys["mic"])
        assertEquals("off", s.lookOf("mic"))
    }

    @Test
    fun truth_rule_press_never_changes_the_look() {
        var s = DeckReducer.pressSent(live(), "mic", "p-1", now = 0)
        assertEquals("off", s.lookOf("mic"))
        assertTrue(s.pending.containsKey("mic"))
        s = DeckReducer.status(s, ActionStatus("p-1", "mic", "pending"), 5)
        s = DeckReducer.status(s, ActionStatus("p-1", "mic", "done"), 10)
        assertEquals("off", s.lookOf("mic"))
        assertFalse(s.pending.containsKey("mic"))
    }

    @Test
    fun pending_goes_slow_after_2s_without_ack_and_expires_after_10s() {
        var s = DeckReducer.pressSent(live(), "mic", "p-1", now = 0)
        s = DeckReducer.tick(s, 1_000)
        assertFalse(s.pending.getValue("mic").slow)
        s = DeckReducer.tick(s, 2_500)
        assertTrue(s.pending.getValue("mic").slow)
        s = DeckReducer.tick(s, 10_500)
        assertFalse(s.pending.containsKey("mic"))
    }

    @Test
    fun acked_press_does_not_go_slow() {
        var s = DeckReducer.pressSent(live(), "mic", "p-1", now = 0)
        s = DeckReducer.status(s, ActionStatus("p-1", "mic", "pending"), 100)
        s = DeckReducer.tick(s, 3_000)
        assertFalse(s.pending.getValue("mic").slow)
    }

    @Test
    fun status_for_an_older_press_is_ignored() {
        var s = DeckReducer.pressSent(live(), "mic", "p-2", now = 0)
        s = DeckReducer.status(s, ActionStatus("p-1", "mic", "done"), 5)
        assertTrue(s.pending.containsKey("mic"))
    }

    @Test
    fun error_shows_for_3s() {
        var s = DeckReducer.pressSent(live(), "mic", "p-1", now = 0)
        s = DeckReducer.status(s, ActionStatus("p-1", "mic", "error", error = ActionError("obs.not-running", "OBS is not running", 2)), 100)
        assertFalse(s.pending.containsKey("mic"))
        assertEquals("obs.not-running", s.errors.getValue("mic").error.code)
        assertTrue(DeckReducer.tick(s, 3_000).errors.isNotEmpty())
        assertTrue(DeckReducer.tick(s, 3_200).errors.isEmpty())
    }

    @Test
    fun disconnect_drops_state_and_pending_so_nothing_stale_is_shown() {
        var s = DeckReducer.pressSent(live(), "mic", "p-1", 0)
        s = DeckReducer.disconnected(s)
        assertFalse(s.live)
        assertTrue(s.keys.isEmpty())
        assertTrue(s.pending.isEmpty())
        assertEquals(-1, s.seq)
        assertEquals(Conn.DISCONNECTED, s.connection.state)
        assertEquals(layout, s.layout) // layout kept so the grid can be drawn grey
    }

    @Test
    fun folders_open_and_close_and_navigate_switches_profile() {
        var s = DeckReducer.openFolder(live(), "apps")
        assertTrue(s.visibleKeys.any { it.isBack == true })
        s = DeckReducer.closeFolder(s)
        assertNull(s.location!!.folderId)
        val nav = DeckReducer.navigate(s, Navigate("nope"))
        assertEquals("work", nav.location!!.profileId)
    }

    @Test
    fun new_layout_keeps_the_current_place_when_possible() {
        var s = DeckReducer.openFolder(live(), "apps")
        s = DeckReducer.layout(s, layout.copy(rev = 8))
        assertEquals("apps", s.location!!.folderId)
    }

    @Test
    fun running_recipe_shows_progress_and_does_not_expire_while_it_reports() {
        var s = DeckReducer.pressSent(live(), "go_live", "p-1", 0)
        s = DeckReducer.status(s, ActionStatus("p-1", "go_live", "pending"), 10)
        for (t in 1..60) s = DeckReducer.tick(DeckReducer.status(s, ActionStatus("p-1", "go_live", "running", step = 3, steps = 5, text = "Starting soon… ${60 - t}s"), t * 1000L), t * 1000L + 500)
        val p = s.pending["go_live"]!!
        assertEquals(3 to 5, p.step to p.steps)
        assertEquals("Starting soon… 0s", p.text)
        s = DeckReducer.tick(s, 60_000L + 10_001L)
        assertEquals(null, s.pending["go_live"]) // silence after the last status → expires as before
    }
}
