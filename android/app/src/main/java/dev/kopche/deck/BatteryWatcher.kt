package dev.kopche.deck

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.BatteryManager

/**
 * This phone's battery for battery tiles (M11, device-status). Calls [onChange] only when the percent or
 * "plugged in" changes, not on every temperature/voltage broadcast.
 */
class BatteryWatcher(private val context: Context, private val onChange: (Status) -> Unit) {
    data class Status(val percent: Int, val charging: Boolean)

    @Volatile var current: Status? = null
        private set

    private val receiver = object : BroadcastReceiver() {
        override fun onReceive(c: Context, intent: Intent) = read(intent)
    }

    fun start() {
        context.registerReceiver(receiver, IntentFilter(Intent.ACTION_BATTERY_CHANGED))?.let(::read)
    }

    fun stop() = runCatching { context.unregisterReceiver(receiver) }.let { }

    private fun read(intent: Intent) {
        val s = parse(intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1), intent.getIntExtra(BatteryManager.EXTRA_SCALE, -1),
            intent.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0)) ?: return
        if (s == current) return
        current = s
        onChange(s)
    }

    companion object {
        /** Null when the phone gives no usable level. */
        fun parse(level: Int, scale: Int, plugged: Int): Status? =
            if (level < 0 || scale <= 0) null else Status((level * 100 / scale).coerceIn(0, 100), plugged != 0)
    }
}
