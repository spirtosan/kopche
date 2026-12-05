package dev.kopche.deck.log

import android.util.Log

/**
 * Logs to logcat under tag "Kopche" in a greppable "AREA key=value …" format (docs/ux.md §10).
 * E2E tests read these lines with `adb logcat -s Kopche`. Keeps the last 20 events for diagnostics.
 */
object KLog {
    const val TAG = "Kopche"
    private const val KEEP = 20
    private val recent = ArrayDeque<String>()

    /** Set to false in JVM unit tests (android.util.Log is not available there). */
    @Volatile var toLogcat = true

    fun i(area: String, vararg fields: Pair<String, Any?>) = write(Log.INFO, area, fields)
    fun w(area: String, vararg fields: Pair<String, Any?>) = write(Log.WARN, area, fields)
    fun d(area: String, vararg fields: Pair<String, Any?>) = write(Log.DEBUG, area, fields)

    fun recentEvents(): List<String> = synchronized(recent) { recent.toList() }

    private fun write(level: Int, area: String, fields: Array<out Pair<String, Any?>>) {
        val line = buildString {
            append(area)
            fields.forEach { (k, v) -> append(' ').append(k).append('=').append(v.toString().replace(' ', '_')) }
        }
        if (level >= Log.INFO) synchronized(recent) {
            recent.addLast(line)
            while (recent.size > KEEP) recent.removeFirst()
        }
        if (toLogcat) Log.println(level, TAG, line)
    }
}
