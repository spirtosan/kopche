package dev.kopche.deck.protocol

import com.networknt.schema.InputFormat
import com.networknt.schema.JsonSchemaFactory
import com.networknt.schema.SchemaLocation
import com.networknt.schema.SpecVersion
import java.io.File

/** Validates JSON against docs/schemas (the same files the agent tests use). */
object Schemas {
    val repoRoot: File = generateSequence(File("").absoluteFile) { it.parentFile }
        .first { File(it, "docs/schemas").isDirectory }
    val dir = File(repoRoot, "docs/schemas")

    private val factory = JsonSchemaFactory.getInstance(SpecVersion.VersionFlag.V202012) { b ->
        b.schemaMappers { m -> m.mapPrefix("https://schemas.kopche.dev/v1/", dir.toURI().toString()) }
    }

    fun errors(json: String, schema: String): Set<String> =
        factory.getSchema(SchemaLocation.of("https://schemas.kopche.dev/v1/$schema"))
            .validate(json, InputFormat.JSON).map { it.message }.toSet()

    fun assertValidMessage(json: String) {
        val type = Codec.json.parseToJsonElement(json).let { (it as kotlinx.serialization.json.JsonObject)["type"].toString().trim('"') }
        val own = errors(json, "$type.schema.json")
        check(own.isEmpty()) { "'$type' violates its schema: $own\n$json" }
        val union = errors(json, "message.schema.json")
        check(union.isEmpty()) { "'$type' violates message.schema.json: $union\n$json" }
    }
}
