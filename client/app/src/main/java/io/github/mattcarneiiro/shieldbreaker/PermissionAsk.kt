package io.github.mattcarneiiro.shieldbreaker

import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import java.util.UUID

/** How a question of the tablet stands on the PC. */
internal enum class GrantAnswer(val wire: String) {
    WAITING("waiting"), ALLOWED("allowed"), DECLINED("declined"), BUSY("busy"), UNKNOWN("unknown"),
    UNAVAILABLE("unavailable")
}

/**
 * Asks the PC for a permission, or asks how that question stands. [what] is a permission ID or a request type that
 * needs one. It grants nothing: only the person at the PC does.
 */
internal class GrantAskRequest(what: String, id: UUID = UUID.randomUUID()) :
    DevRequest<GrantAnswer>("grant_ask", mapOf("for" to what), id = id) {

    init {
        require(WANTED.matches(what))
    }

    override fun read(status: String, data: Map<String, Any?>?): GrantAnswer? =
        if (data == null) GrantAnswer.entries.firstOrNull { it.wire == status } else null

    private companion object {
        val WANTED = Regex("[a-z][a-z0-9]{0,30}\\.[a-z][a-z0-9]{0,30}|[a-z][a-z0-9_]{1,31}")
    }
}

/**
 * Asks the PC for what it blocked, one question at a time, for every screen. [ask] is all that a screen calls: the bar
 * waits, says how it ended and tells [onAllowed], so that a lock can go. What was refused is never sent again here.
 */
internal class PermissionAsk(private val bar: RemotePanel) : PcPart {
    private class Question(val what: String, val name: CharSequence)

    /** Called with what was asked, when the PC allows it. */
    val onAllowed = mutableListOf<(String) -> Unit>()

    private val handler = Handler(Looper.getMainLooper())
    private var requests: SmallRequests? = null
    private var open: Question? = null
    // The PC keeps a question that the tablet left for a few seconds, and is busy with it until then.
    private var left = 0L
    private val poll = object : Runnable {
        override fun run() {
            val question = open ?: return
            requests?.submit(KEY, GrantAskRequest(question.what)) { answered(question, it) }
            handler.postDelayed(this, POLL_MILLIS)
        }
    }

    override fun attach(requests: SmallRequests) {
        this.requests = requests
    }

    override fun detach() {
        requests = null
        open = null
        handler.removeCallbacks(poll)
        bar.endWaiting()
    }

    /** [what] is a permission ID or a request type. [name] is how the bar calls it. */
    fun ask(what: String, name: CharSequence) {
        if (requests == null) return bar.offline()
        if (open?.what != what) {
            if (open != null) left = SystemClock.uptimeMillis()
            open = Question(what, name)
            handler.removeCallbacks(poll)
            poll.run()
        }
        bar.waiting(what, name, ::cancel)
    }

    /** The PC closes its window after a few seconds without a question. */
    private fun cancel() {
        left = SystemClock.uptimeMillis()
        end()
    }

    private fun end() {
        open = null
        handler.removeCallbacks(poll)
        bar.endWaiting()
    }

    private fun answered(question: Question, outcome: DevOutcome<GrantAnswer>) {
        // A late answer to a question that the user left.
        if (open !== question) return
        val answer = (outcome as? DevOutcome.Reply)?.value ?: GrantAnswer.UNAVAILABLE
        if (answer == GrantAnswer.WAITING) return
        if (answer == GrantAnswer.BUSY && left > 0 && SystemClock.uptimeMillis() - left < LEFT_MILLIS) return
        end()
        when (answer) {
            GrantAnswer.ALLOWED -> {
                onAllowed.forEach { it(question.what) }
                bar.allowed(question.name)
            }
            GrantAnswer.DECLINED -> bar.caution(R.string.ask_declined, R.string.ask_declined_hint)
            GrantAnswer.BUSY -> bar.caution(R.string.ask_busy, R.string.ask_busy_hint)
            else -> bar.caution(R.string.ask_unavailable, R.string.ask_unavailable_hint)
        }
    }

    private companion object {
        const val KEY = "grant"
        const val POLL_MILLIS = 1_000L
        const val LEFT_MILLIS = 8_000L
    }
}
