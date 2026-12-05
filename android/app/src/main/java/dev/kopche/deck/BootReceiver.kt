package dev.kopche.deck

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.provider.Settings
import dev.kopche.deck.log.KLog

/**
 * Dedicated-deck mode: open the deck when the phone starts (docs/ux.md §8). Android lets an app open a screen from
 * the background only with "display over other apps"; Xiaomi/Huawei also need their own autostart switch — the
 * "Make this deck reliable" screen walks the user through both. Best effort by design.
 */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action == ACTION_TEST_BOOT && !BuildConfig.DEBUG) return
        val prefs = context.getSharedPreferences("kopche", Context.MODE_PRIVATE)
        if (!prefs.getBoolean(PREF_START_ON_BOOT, false)) return
        KLog.i("BOOT", "event" to "start-on-boot", "action" to intent.action, "overlay" to Settings.canDrawOverlays(context))
        runCatching {
            context.startActivity(Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        }.onFailure { KLog.i("BOOT", "event" to "start-failed", "error" to it.message) }
    }

    companion object {
        const val PREF_START_ON_BOOT = "startOnBoot"
        const val ACTION_TEST_BOOT = "dev.kopche.deck.TEST_BOOT"
    }
}
