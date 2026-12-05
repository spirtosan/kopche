package dev.kopche.deck.protocol

import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import java.io.File

class CodecTest {
    private val examples = File(Schemas.dir, "examples").listFiles()!!.sortedBy { it.name }

    @Test
    fun every_example_is_valid_and_round_trips() {
        assertTrue(examples.size >= Codec.knownTypes.size)
        for (f in examples) {
            val json = f.readText()
            Schemas.assertValidMessage(json)
            val m = Codec.decode(json)
            assertEquals(f.nameWithoutExtension.substringBefore("--"), Codec.typeOf(m)) // editor--folder-add = another editor example
            val again = Codec.encode(m)
            Schemas.assertValidMessage(again)
            assertEquals("round trip of ${f.name}", stripNulls(Codec.json.parseToJsonElement(json)), Codec.json.parseToJsonElement(again))
        }
    }

    @Test
    fun every_known_type_has_an_example() {
        val names = examples.map { it.nameWithoutExtension }.toSet()
        for (t in Codec.knownTypes) assertTrue("no example for $t", t in names)
    }

    @Test
    fun invalid_fixtures_fail_schema_validation() {
        File(Schemas.dir, "invalid").listFiles()!!.filterNot { it.name.startsWith("config.") }.forEach { f ->
            val schema = f.name.substringBefore("--") + ".schema.json"
            assertTrue("${f.name} should be invalid", Schemas.errors(f.readText(), schema).isNotEmpty())
        }
    }

    @Test
    fun messages_the_deck_sends_are_schema_valid() {
        val sent = listOf(
            Auth("d-1", "", "0.1.0", 1, DeviceInfo("Xiaomi", "25080RABDG", 36, "16"), ScreenInfo(1280, 2772, 480, "portrait"), "usb", "bg"),
            Press("p-1", "mic", "work", "p1", "tap", 1L),
            Press("p-2", "mic", "work", "p1", "long", 2L, folderId = "apps"),
            Ping("h-1", 10L, 42L),
            Ping("h-2", 10L, -1L),
            Resync(41L),
            DeviceSettings(Grid(4, 6), "portrait", listOf("work")),
            DeviceStatus(87, true),
        )
        sent.forEach { Schemas.assertValidMessage(Codec.encode(it)) }
    }

    @Test
    fun unknown_type_is_tolerated() {
        assertEquals(Unknown("teleport"), Codec.decode("""{"type":"teleport","v":1,"x":2}"""))
    }

    @Test
    fun malformed_messages_throw() {
        listOf("nope", "[1]", """{"v":1}""", """{"type":"press","v":2}""", """{"type":"press","v":1,"id":"x"}""").forEach {
            try { Codec.decode(it); fail("should throw: $it") } catch (_: ProtocolException) { }
        }
    }

    @Test
    fun unknown_fields_are_ignored() {
        val m = Codec.decode("""{"type":"pong","v":1,"id":"h","ts":1,"serverTime":2,"stateSeq":3,"future":true}""")
        assertEquals(Pong("h", 1, 2, 3), m)
    }

    private fun stripNulls(e: JsonElement): JsonElement = when (e) {
        is JsonObject -> JsonObject(e.filterValues { it !is JsonNull }.mapValues { stripNulls(it.value) })
        is JsonArray -> JsonArray(e.map(::stripNulls))
        else -> e
    }
}
