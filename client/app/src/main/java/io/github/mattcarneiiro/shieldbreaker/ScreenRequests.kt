package io.github.mattcarneiiro.shieldbreaker

import android.os.Handler
import android.os.Looper
import com.google.gson.JsonArray
import com.google.gson.JsonObject
import java.util.UUID

/** One piece as the PC sent it. The name is there for a program, a filled slot or a piece that the owner named. */
internal data class ScreenPiece(val id: String, val name: String? = null, val blocked: Boolean = false)

internal data class ScreenPage(val name: String, val pieces: List<ScreenPiece>)

/** Everything that the tablet shows. [version] changes with anything in it; empty means that there is none yet. */
internal data class ScreenLayout(val version: String = "", val pages: List<ScreenPage> = emptyList()) {
    /** The `data` of the reply, which is also what the tablet keeps. */
    fun json() = JsonObject().also { root ->
        root.addProperty("screen", version)
        root.add("pages", JsonArray().also { list ->
            for (page in pages) list.add(JsonObject().also { entry ->
                entry.addProperty("name", page.name)
                entry.add("pieces", JsonArray().also { pieces ->
                    for (piece in page.pieces) pieces.add(JsonObject().also {
                        it.addProperty("id", piece.id)
                        piece.name?.let { name -> it.addProperty("name", name) }
                        if (piece.blocked) it.addProperty("blocked", true)
                    })
                })
            })
        })
    }

    companion object {
        const val MAX_BYTES = 16 * 1024
        /** The reply is one level deeper than the other replies: pages, then pieces, then a piece. */
        const val DEPTH = 6
        private const val MOST_PAGES = 8
        private const val MOST_PIECES = 24
        private const val LONGEST_PAGE_NAME = 32
        private const val LONGEST_PIECE_NAME = 64
        private val VERSION = Regex("[0-9a-f]{16}")
        private val ID = Regex("action:[a-z]+\\.[a-z0-9]+|program:[0-9a-f]{16}|(tool|live):[a-z]+")

        /** Null for anything that the contract does not allow. */
        fun read(data: Map<String, Any?>): ScreenLayout? {
            if (data.keys != setOf("screen", "pages")) return null
            val version = (data["screen"] as? String)?.takeIf(VERSION::matches) ?: return null
            val pages = data["pages"] as? List<*> ?: return null
            if (pages.size > MOST_PAGES) return null
            return ScreenLayout(version, pages.map { page(it) ?: return null })
        }

        private fun page(value: Any?): ScreenPage? {
            val map = value as? Map<*, *> ?: return null
            if (map.keys != setOf("name", "pieces")) return null
            val name = name(map["name"], LONGEST_PAGE_NAME) ?: return null
            val pieces = map["pieces"] as? List<*> ?: return null
            if (pieces.size > MOST_PIECES) return null
            return ScreenPage(name, pieces.map { piece(it) ?: return null })
        }

        private fun piece(value: Any?): ScreenPiece? {
            val map = value as? Map<*, *> ?: return null
            if (map.keys.any { it != "id" && it != "name" && it != "blocked" }) return null
            val id = (map["id"] as? String)?.takeIf { it.length <= 40 && ID.matches(it) } ?: return null
            val name = if ("name" in map) name(map["name"], LONGEST_PIECE_NAME) ?: return null else null
            if ("blocked" in map && map["blocked"] != true) return null
            return ScreenPiece(id, name, "blocked" in map)
        }

        private fun name(value: Any?, most: Int): String? =
            (value as? String)?.takeIf { it.length in 1..most && it.none(Char::isISOControl) }
    }
}

internal sealed interface ScreenReply {
    data object Same : ScreenReply
    data class Changed(val layout: ScreenLayout) : ScreenReply
}

internal class ScreenRequest(known: String, id: UUID = UUID.randomUUID()) : DevRequest<ScreenReply>(
    "screen_get", mapOf("known" to known), ScreenLayout.MAX_BYTES, id, ScreenLayout.DEPTH) {

    init {
        require(known.isEmpty() || KNOWN.matches(known))
    }

    override fun read(status: String, data: Map<String, Any?>?): ScreenReply? = when (status) {
        "same" -> if (data == null) ScreenReply.Same else null
        "ok" -> data?.let(ScreenLayout::read)?.let(ScreenReply::Changed)
        else -> null
    }

    private companion object {
        val KNOWN = Regex("[0-9a-f]{16}")
    }
}

internal enum class ScreenOpenStatus(val wire: String) {
    OPENED("opened"), UNKNOWN("unknown"), FAILED("failed"), LOCKED("locked")
}

/** Opens a program that is on the screen. */
internal class ScreenOpenRequest(program: String, id: UUID = UUID.randomUUID()) :
    DevRequest<ScreenOpenStatus>("screen_open", mapOf("id" to program), id = id) {

    init {
        require(PROGRAM.matches(program))
    }

    override fun read(status: String, data: Map<String, Any?>?): ScreenOpenStatus? =
        if (data == null) ScreenOpenStatus.entries.firstOrNull { it.wire == status } else null

    private companion object {
        val PROGRAM = Regex("[0-9a-f]{16}")
    }
}

/** Asks the PC each second for its screen, while connected. [known] says what the tablet has. */
internal class ScreenSync(private val known: () -> String, private val changed: (ScreenLayout) -> Unit) : PcPart {
    private val handler = Handler(Looper.getMainLooper())
    private var requests: SmallRequests? = null
    private val tick = Runnable { ask() }

    override fun attach(requests: SmallRequests) {
        this.requests = requests
        handler.removeCallbacks(tick)
        ask()
    }

    override fun detach() {
        requests = null
        handler.removeCallbacks(tick)
    }

    private fun ask() {
        val queue = requests ?: return
        queue.submit("screen", ScreenRequest(known())) { outcome ->
            if (requests !== queue) return@submit
            ((outcome as? DevOutcome.Reply)?.value as? ScreenReply.Changed)?.let { changed(it.layout) }
            handler.removeCallbacks(tick)
            handler.postDelayed(tick, EVERY_MILLIS)
        }
    }

    private companion object {
        const val EVERY_MILLIS = 1_000L
    }
}
