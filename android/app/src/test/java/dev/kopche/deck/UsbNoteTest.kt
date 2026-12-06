package dev.kopche.deck

import dev.kopche.deck.store.SettingsHint
import dev.kopche.deck.store.UsbNote
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** M22: the "Connected over Wi-Fi" note: once per start; "Don't show again" is for good. */
class UsbNoteTest {
    private class MapFlags : SettingsHint.Flags {
        val map = mutableMapOf<String, Boolean>()
        override fun get(name: String) = map[name] == true
        override fun set(name: String) { map[name] = true }
    }

    @Test
    fun closing_hides_it_only_until_the_next_start() {
        val flags = MapFlags()
        val note = UsbNote(flags)
        note.closeForNow()
        assertFalse(note.visible.value)
        assertTrue(UsbNote(flags).visible.value)
    }

    @Test
    fun dont_show_again_is_for_good() {
        val flags = MapFlags()
        UsbNote(flags).dontShowAgain()
        assertFalse(UsbNote(flags).visible.value)
    }

    @Test
    fun how_opens_the_guide_in_the_phones_language() {
        assertEquals("https://github.com/spirtosan/kopche/blob/main/docs/guide/bg/usb.md", UsbNote.guideUrl("bg"))
        assertEquals("https://github.com/spirtosan/kopche/blob/main/docs/guide/en/usb.md", UsbNote.guideUrl("de"))
    }
}
