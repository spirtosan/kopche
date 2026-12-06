package dev.kopche.deck.protocol

import kotlinx.serialization.KSerializer
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

class ProtocolException(message: String) : Exception(message)

/** JSON encode/decode of protocol messages. Nulls are omitted, unknown fields ignored. */
object Codec {
    val json = Json {
        ignoreUnknownKeys = true
        explicitNulls = false
        encodeDefaults = true
    }

    private class Entry<T : Message>(val type: String, val serializer: KSerializer<T>, val cls: Class<T>)

    private val entries = listOf(
        Entry("hello", Hello.serializer(), Hello::class.java),
        Entry("auth", Auth.serializer(), Auth::class.java),
        Entry("auth-ok", AuthOk.serializer(), AuthOk::class.java),
        Entry("auth-error", AuthError.serializer(), AuthError::class.java),
        Entry("pair-request", PairRequest.serializer(), PairRequest::class.java),
        Entry("pair-ok", PairOk.serializer(), PairOk::class.java),
        Entry("layout", Layout.serializer(), Layout::class.java),
        Entry("navigate", Navigate.serializer(), Navigate::class.java),
        Entry("state-snapshot", StateSnapshot.serializer(), StateSnapshot::class.java),
        Entry("state-update", StateUpdate.serializer(), StateUpdate::class.java),
        Entry("resync", Resync.serializer(), Resync::class.java),
        Entry("press", Press.serializer(), Press::class.java),
        Entry("action-status", ActionStatus.serializer(), ActionStatus::class.java),
        Entry("ping", Ping.serializer(), Ping::class.java),
        Entry("pong", Pong.serializer(), Pong::class.java),
        Entry("device-settings", DeviceSettings.serializer(), DeviceSettings::class.java),
        Entry("device-status", DeviceStatus.serializer(), DeviceStatus::class.java),
        Entry("editor", Editor.serializer(), Editor::class.java),
        Entry("editor-result", EditorResult.serializer(), EditorResult::class.java),
        Entry("error", ErrorMsg.serializer(), ErrorMsg::class.java),
        Entry("notice", Notice.serializer(), Notice::class.java),
        Entry("chat", Chat.serializer(), Chat::class.java),
    )
    private val byType = entries.associateBy { it.type }
    private val byClass = entries.associateBy { it.cls }

    val knownTypes: Set<String> get() = byType.keys

    fun typeOf(m: Message): String = if (m is Unknown) m.type else byClass.getValue(m.javaClass).type

    fun encode(m: Message): String {
        @Suppress("UNCHECKED_CAST")
        val entry = byClass[m.javaClass] as? Entry<Message> ?: throw IllegalArgumentException("cannot encode ${m.javaClass}")
        val body = json.encodeToJsonElement(entry.serializer, m).jsonObject
        // "type" first, then "v", then the rest (nice for logs; order is not significant).
        return buildJsonObject {
            put("type", JsonPrimitive(entry.type))
            put("v", body["v"] ?: JsonPrimitive(PROTOCOL_VERSION))
            body.forEach { (k, v) -> if (k != "v") put(k, v) }
        }.toString()
    }

    fun decode(text: String): Message {
        val obj: JsonObject = try {
            json.parseToJsonElement(text).jsonObject
        } catch (e: Exception) {
            throw ProtocolException("not a JSON object: ${e.message}")
        }
        val type = (obj["type"] as? JsonPrimitive)?.takeIf { it.isString }?.content
            ?: throw ProtocolException("missing 'type'")
        val v = obj["v"]?.jsonPrimitive?.intOrNull
        if (v != PROTOCOL_VERSION) throw ProtocolException("unsupported 'v': $v")
        val entry = byType[type] ?: return Unknown(type, v)
        val body = JsonObject(obj - "type")
        return try {
            json.decodeFromJsonElement(entry.serializer, body)
        } catch (e: SerializationException) {
            throw ProtocolException("invalid '$type': ${e.message}")
        } catch (e: IllegalArgumentException) {
            throw ProtocolException("invalid '$type': ${e.message}")
        }
    }
}
