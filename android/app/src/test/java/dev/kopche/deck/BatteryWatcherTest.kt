package dev.kopche.deck

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class BatteryWatcherTest {
    @Test
    fun `reads percent and plugged in`() {
        assertEquals(BatteryWatcher.Status(87, true), BatteryWatcher.parse(87, 100, 2))
        assertEquals(BatteryWatcher.Status(50, false), BatteryWatcher.parse(128, 256, 0))
        assertEquals(BatteryWatcher.Status(100, false), BatteryWatcher.parse(120, 100, 0))
    }

    @Test
    fun `no level means nothing to report`() {
        assertNull(BatteryWatcher.parse(-1, 100, 0))
        assertNull(BatteryWatcher.parse(50, 0, 0))
    }
}
