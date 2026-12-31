package io.github.mattcarneiiro.shieldbreaker

import com.google.gson.JsonObject
import com.google.gson.Strictness
import com.google.gson.stream.JsonReader
import com.google.gson.stream.JsonToken
import java.io.IOException
import java.io.StringReader
import java.nio.ByteBuffer
import java.util.UUID
import java.util.concurrent.atomic.AtomicReference

internal sealed interface DevOutcome<out T> {
    /** The PC owner has not granted this request. */
    data object Blocked : DevOutcome<Nothing>
    data class Reply<T>(val value: T) : DevOutcome<T>
}

/**
 * One developer request and its strict reply. Arguments are flat strings. Use a new instance for every send,
 * and never resend a request that changes something on the PC.
 */
internal abstract class DevRequest<T : Any>(
    val type: String,
    private val arguments: Map<String, String> = emptyMap(),
    val maxReplyBytes: Int = ProbeRequest.MAX_BYTES,
    private val id: UUID = UUID.randomUUID(),
    private val depth: Int = StrictJson.MAX_DEPTH
) {
    /** Validates the status and data. Numbers are Long. Return null for anything the contract does not allow. */
    protected abstract fun read(status: String, data: Map<String, Any?>?): T?

    fun encode(): ByteArray = JsonObject().apply {
        addProperty("version", 1)
        addProperty("type", type)
        addProperty("requestId", id.toString())
        arguments.forEach(::addProperty)
    }.toString().toByteArray()

    fun decode(bytes: ByteArray): DevOutcome<T>? {
        if (bytes.size !in 1..maxReplyBytes) return null
        val root = StrictJson.parse(bytes, depth) ?: return null
        if (root["version"] != 1L || root["type"] != "${type}_ack" || root["requestId"] != id.toString()) return null
        val status = root["status"] as? String ?: return null
        val hasData = "data" in root
        if (root.size != if (hasData) 5 else 4) return null
        if (status == "blocked") return if (hasData) null else DevOutcome.Blocked
        @Suppress("UNCHECKED_CAST")
        val data = if (hasData) root["data"] as? Map<String, Any?> ?: return null else null
        return read(status, data)?.let { DevOutcome.Reply(it) }
    }
}

/** Reads one JSON object. Rejects duplicate keys, fractions, trailing content and deep nesting. */
internal object StrictJson {
    const val MAX_DEPTH = 5

    fun parse(bytes: ByteArray, most: Int = MAX_DEPTH): Map<String, Any?>? = try {
        val text = Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes)).toString()
        if (text.startsWith('\uFEFF')) null
        else JsonReader(StringReader(text)).use { reader ->
            reader.strictness = Strictness.STRICT
            if (reader.peek() != JsonToken.BEGIN_OBJECT) return null
            val root = readObject(reader, 1, most)
            if (reader.peek() == JsonToken.END_DOCUMENT) root else null
        }
    } catch (_: IOException) {
        null
    } catch (_: IllegalStateException) {
        null
    }

    private fun readObject(reader: JsonReader, depth: Int, most: Int): Map<String, Any?> {
        if (depth > most) throw IOException("Too deep")
        val values = linkedMapOf<String, Any?>()
        reader.beginObject()
        while (reader.hasNext()) {
            val key = reader.nextName()
            if (key in values) throw IOException("Duplicate key")
            values[key] = readValue(reader, depth, most)
        }
        reader.endObject()
        return values
    }

    private fun readValue(reader: JsonReader, depth: Int, most: Int): Any? = when (reader.peek()) {
        JsonToken.BEGIN_OBJECT -> readObject(reader, depth + 1, most)
        JsonToken.BEGIN_ARRAY -> {
            if (depth == most) throw IOException("Too deep")
            val items = mutableListOf<Any?>()
            reader.beginArray()
            while (reader.hasNext()) items.add(readValue(reader, depth + 1, most))
            reader.endArray()
            items
        }
        JsonToken.STRING -> reader.nextString()
        JsonToken.BOOLEAN -> reader.nextBoolean()
        JsonToken.NULL -> {
            reader.nextNull()
            null
        }
        JsonToken.NUMBER -> {
            val token = reader.nextString()
            token.toLongOrNull()?.takeIf { it.toString() == token } ?: throw IOException("Not a plain integer")
        }
        else -> throw IOException("Unexpected token")
    }
}

/** Pairs a request with the callback that receives its typed reply on the main thread. */
internal class DevCall<T : Any>(private val request: DevRequest<T>, private val onReply: (DevOutcome<T>) -> Unit) {
    val maxReplyBytes get() = request.maxReplyBytes
    fun encode() = request.encode()

    /** Decodes on the connection worker. The returned function delivers the reply on the main thread. */
    fun decode(bytes: ByteArray): (() -> Unit)? = request.decode(bytes)?.let { reply -> { onReply(reply) } }
}

/** One queue per socket. Closing a connection discards its queued request. */
internal class DevQueue {
    private val queued = AtomicReference<DevCall<*>?>()
    fun submit(call: DevCall<*>) = queued.compareAndSet(null, call)
    fun take(): DevCall<*>? = queued.getAndSet(null)
}
