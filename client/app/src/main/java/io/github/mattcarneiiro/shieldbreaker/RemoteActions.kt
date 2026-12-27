package io.github.mattcarneiiro.shieldbreaker

import java.io.Closeable
import java.net.ProtocolException
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.TimeUnit

internal enum class RemoteAction(
    val id: String,
    val optionLabel: Int,
    val feedbackLabel: Int = optionLabel,
    val reportsCounter: Boolean = false
) {
    INCREMENT("counter.increment", R.string.increment_pc, R.string.pc_add, reportsCounter = true),
    RESET("counter.reset", R.string.reset_pc_counter, R.string.pc_reset, reportsCounter = true),
    SELECT_ALL("keyboard.selectall", R.string.shortcut_select_all),
    FIND("keyboard.find", R.string.shortcut_find)
}

internal enum class ActionStatus(val wireName: String) {
    EXECUTED("executed"), DENIED("denied"), DUPLICATE("duplicate"), LIMIT("limit"), FAILED("failed")
}

internal data class ActionFeedback(val status: ActionStatus, val counterValue: Long? = null) {
    init {
        require(counterValue == null || status == ActionStatus.EXECUTED)
    }
}

/** One socket owns this queue. A new connection never inherits work from the old one. */
internal class RemoteActions : Closeable {
    private val queue = ArrayBlockingQueue<RemoteAction>(1)
    private var busy = false
    private var closed = false

    @Synchronized
    fun submit(action: RemoteAction): Boolean {
        if (busy || closed) return false
        busy = true
        queue.add(action)
        return true
    }

    // Only the connection worker touches the stream, including during state refreshes.
    fun processNext(waitNanos: Long, exchange: (ProbeRequest) -> ProbeReply?): ActionFeedback? {
        val action = queue.poll(waitNanos, TimeUnit.NANOSECONDS) ?: return null
        val feedback = exchange(ProbeRequest(action = action))?.feedback
            ?: throw ProtocolException("Invalid action acknowledgement")
        synchronized(this) { busy = false }
        return feedback
    }

    @Synchronized
    override fun close() {
        closed = true
        queue.clear()
    }
}
