package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID

internal sealed interface AudioReply {
    data class Volume(val level: Int, val muted: Boolean) : AudioReply
    /** The PC has no sound output. */
    data object Unavailable : AudioReply
}

/** The volume of the PC. Both requests are answered with the level and the mute as they are after the change. */
internal class AudioRequest private constructor(type: String, arguments: Map<String, String>, id: UUID) :
    DevRequest<AudioReply>(type, arguments, id = id) {

    override fun read(status: String, data: Map<String, Any?>?): AudioReply? {
        if (status == "unavailable") return if (data == null) AudioReply.Unavailable else null
        if (status != "ok" || data?.size != 2) return null
        val level = data["level"] as? Long ?: return null
        val muted = data["muted"] as? Boolean ?: return null
        return if (level in 0..100) AudioReply.Volume(level.toInt(), muted) else null
    }

    companion object {
        fun state(id: UUID = UUID.randomUUID()) = AudioRequest("audio_state", emptyMap(), id)

        fun level(level: Int, id: UUID = UUID.randomUUID()): AudioRequest {
            require(level in 0..100)
            return AudioRequest("audio_set", mapOf("level" to "$level"), id)
        }

        fun mute(muted: Boolean, id: UUID = UUID.randomUUID()) =
            AudioRequest("audio_set", mapOf("muted" to "$muted"), id)
    }
}
