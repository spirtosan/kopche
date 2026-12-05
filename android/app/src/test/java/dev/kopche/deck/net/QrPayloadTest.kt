package dev.kopche.deck.net

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class QrPayloadTest {
    private val good = "kopche://pair?v=1&a=6f1c2d0e-5b7a&n=GAMING%20PC&h=192.168.1.20%2C10.0.0.5&p=48200&s=Zk3P_9xYqL2mN8vRt4WcHg"

    @Test
    fun parses_the_agents_qr_format() {
        val t = QrPayload.parse(good)!!
        assertEquals("6f1c2d0e-5b7a", t.agentId)
        assertEquals("GAMING PC", t.agentName)
        assertEquals(listOf("192.168.1.20", "10.0.0.5"), t.hosts)
        assertEquals(48200, t.port)
        assertEquals("Zk3P_9xYqL2mN8vRt4WcHg", t.pairingSecret)
    }

    @Test
    fun empty_host_list_is_fine_for_usb_only_pcs() {
        assertEquals(emptyList<String>(), QrPayload.parse(good.replace("h=192.168.1.20%2C10.0.0.5", "h="))!!.hosts)
    }

    @Test
    fun rejects_anything_else() {
        listOf(
            "https://example.com",
            "kopche://other?v=1",
            good.replace("v=1", "v=2"),
            good.replace("&s=Zk3P_9xYqL2mN8vRt4WcHg", ""),
            good.replace("s=Zk3P_9xYqL2mN8vRt4WcHg", "s=short"),
            good.replace("p=48200", "p=99999"),
            good.replace("a=6f1c2d0e-5b7a", "a="),
            "not a uri at all %%%",
        ).forEach { assertNull(it, QrPayload.parse(it)) }
    }
}
