package dev.kopche.deck.store

import android.content.SharedPreferences
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * The "Hold for Settings" hint next to the gear: the first tester could not find Settings (a quick tap on the gear
 * does nothing). Shown on every start until Settings is opened once on this phone, then never again. Kept in the
 * app's own preferences: it survives restarts and updates, a fresh install shows it again (no backup restore).
 */
class SettingsHint(private val flags: Flags) {
    /** One remembered yes/no per name (SharedPreferences in the app, a map in tests). */
    interface Flags {
        fun get(name: String): Boolean
        fun set(name: String)
    }

    private val _visible = MutableStateFlow(!flags.get(KEY))
    val visible: StateFlow<Boolean> = _visible.asStateFlow()

    fun settingsOpened() {
        if (!_visible.value) return
        flags.set(KEY)
        _visible.value = false
    }

    companion object {
        const val KEY = "settingsHintSeen"

        fun of(prefs: SharedPreferences) = SettingsHint(object : Flags {
            override fun get(name: String) = prefs.getBoolean(name, false)
            override fun set(name: String) { prefs.edit().putBoolean(name, true).apply() }
        })
    }
}
