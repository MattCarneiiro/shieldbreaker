package io.github.mattcarneiiro.shieldbreaker

import java.util.concurrent.Semaphore

/** A part of a screen that talks to the PC by itself. It gets a new queue with each connection. */
internal interface PcPart {
    fun attach(requests: SmallRequests)
    fun detach()
}

/**
 * Requests of the parts of a screen for one socket. They never occupy the one request of the tools. A waiting request
 * is replaced by a newer one with the same key, so a slider or a reading that repeats can't fill the queue.
 */
internal class SmallRequests(private val wake: Semaphore = Semaphore(0)) {
    private val waiting = LinkedHashMap<String, DevCall<*>>()

    @get:Synchronized val isEmpty: Boolean get() = waiting.isEmpty()

    /** The answer arrives on the main thread, or never if the connection ends first. */
    fun <T : Any> submit(key: String, request: DevRequest<T>, onReply: (DevOutcome<T>) -> Unit) {
        synchronized(this) { waiting[key] = DevCall(request, onReply) }
        wake.release()
    }

    @Synchronized fun take(): DevCall<*>? {
        val key = waiting.keys.firstOrNull() ?: return null
        return waiting.remove(key)
    }
}
