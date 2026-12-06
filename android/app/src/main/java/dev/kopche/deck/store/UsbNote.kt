package dev.kopche.deck.store

import android.content.SharedPreferences
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * M22: "Connected over Wi-Fi. Want the cable? Turn on USB debugging" — a small note while the deck runs over Wi-Fi.
 * Wi-Fi is fine, so no nagging: it shows once per app start (and hides by itself after a while, see DeckScreen);
 * "Don't show again" hides it for good on this phone.
 */
class UsbNote(private val flags: SettingsHint.Flags) {
    private val _visible = MutableStateFlow(!flags.get(KEY))
    val visible: StateFlow<Boolean> = _visible.asStateFlow()

    /** Closed for this app start (shown again next time). */
    fun closeForNow() { _visible.value = false }

    fun dontShowAgain() {
        flags.set(KEY)
        _visible.value = false
    }

    companion object {
        const val KEY = "usbNoteNever"

        fun of(prefs: SharedPreferences) = UsbNote(object : SettingsHint.Flags {
            override fun get(name: String) = prefs.getBoolean(name, false)
            override fun set(name: String) { prefs.edit().putBoolean(name, true).apply() }
        })

        /** The guide page with the steps (public project pages), in the phone's language. */
        fun guideUrl(language: String): String {
            val lang = if (language == "bg" || language == "ru") language else "en"
            return "https://github.com/spirtosan/kopche/blob/main/docs/guide/$lang/usb.md"
        }
    }
}
