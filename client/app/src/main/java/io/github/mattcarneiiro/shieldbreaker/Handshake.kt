package io.github.mattcarneiiro.shieldbreaker

import com.google.gson.Strictness
import com.google.gson.stream.JsonReader
import com.google.gson.stream.JsonToken
import java.io.IOException
import java.io.StringReader
import java.nio.ByteBuffer
import java.util.UUID

/** One request and its expected response. The ID is never a device identifier. */
internal class Handshake(private val id: UUID = UUID.randomUUID()) {
    fun hello(): ByteArray =
        """{"version":1,"type":"hello","requestId":"$id"}""".toByteArray()

    fun accepts(bytes: ByteArray): Boolean {
        if (bytes.size !in 1..MAX_BYTES) return false
        return try {
            val text = Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes)).toString()
            if (text.startsWith('\uFEFF')) return false
            JsonReader(StringReader(text)).use { reader ->
                reader.strictness = Strictness.STRICT
                if (reader.peek() != JsonToken.BEGIN_OBJECT) return false
                reader.beginObject()
                val seen = mutableSetOf<String>()
                while (reader.hasNext()) {
                    val key = reader.nextName()
                    if (!seen.add(key)) return false
                    val valid = when (key) {
                        "version" -> reader.peek() == JsonToken.NUMBER && reader.nextString() == "1"
                        "type" -> reader.peek() == JsonToken.STRING && reader.nextString() == "hello_ack"
                        "requestId" -> reader.peek() == JsonToken.STRING && reader.nextString() == id.toString()
                        else -> false
                    }
                    if (!valid) return false
                }
                reader.endObject()
                seen.size == 3 && reader.peek() == JsonToken.END_DOCUMENT
            }
        } catch (_: IOException) {
            false // Invalid UTF-8, malformed JSON or incomplete input.
        } catch (_: NumberFormatException) {
            false // Invalid Unicode escape.
        }
    }

    companion object {
        const val MAX_BYTES = 1024
    }
}
