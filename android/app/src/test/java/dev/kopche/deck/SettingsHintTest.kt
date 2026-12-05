package dev.kopche.deck

import dev.kopche.deck.store.SettingsHint
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** "Hold for Settings": shown until Settings opens once on this phone, then never again (also after restarts). */
class SettingsHintTest {
    private class MapFlags : SettingsHint.Flags {
        val map = mutableMapOf<String, Boolean>()
        var writes = 0
        override fun get(name: String) = map[name] == true
        override fun set(name: String) { map[name] = true; writes++ }
    }

    @Test
    fun fresh_phone_shows_the_hint_on_every_start_until_settings_open() {
        val flags = MapFlags()
        repeat(3) { assertTrue(SettingsHint(flags).visible.value) } // app restarts without opening Settings
    }

    @Test
    fun opening_settings_hides_it_for_good() {
        val flags = MapFlags()
        val hint = SettingsHint(flags)
        hint.settingsOpened()
        assertFalse(hint.visible.value)
        assertFalse(SettingsHint(flags).visible.value) // after an app restart
        assertTrue(flags.map[SettingsHint.KEY] == true)
    }

    @Test
    fun opening_settings_again_writes_nothing_more() {
        val flags = MapFlags()
        val hint = SettingsHint(flags)
        hint.settingsOpened(); hint.settingsOpened()
        SettingsHint(flags).settingsOpened()
        assertTrue(flags.writes == 1)
    }
}
