package io.github.mattcarneiiro.shieldbreaker

import android.os.Handler
import android.os.Looper

/** What the tablet knows about the load of the PC. */
internal sealed interface PcState {
    data object Offline : PcState
    /** Connected, and no answer to show yet. */
    data object Reading : PcState
    data object Blocked : PcState
    data object Failed : PcState
    data class Known(val load: PcLoad) : PcState
}

/**
 * The one reading behind the panel and the widget. It asks every few seconds, and only while one of them is on the
 * screen and the app is in front.
 */
internal class PcStatusReader : PcPart {
    private val handler = Handler(Looper.getMainLooper())
    private val tick = Runnable { ask() }
    private var requests: SmallRequests? = null
    private var front = false

    /** The panel or the widget is on the screen. */
    var wanted = false
        set(value) {
            if (field == value) return
            field = value
            restart()
        }

    var state: PcState = PcState.Offline
        private set(value) {
            if (field == value) return
            field = value
            onChange(value)
        }

    var onChange: (PcState) -> Unit = {}

    private val running get() = front && wanted && requests != null

    fun start() {
        front = true
        restart()
    }

    fun stop() {
        front = false
        restart()
    }

    override fun attach(requests: SmallRequests) {
        this.requests = requests
        state = PcState.Reading
        restart()
    }

    /** The PC just allowed it, so the values come now and not after the long wait. */
    fun granted(what: String) {
        if (what == GRANT) restart()
    }

    override fun detach() {
        requests = null
        handler.removeCallbacks(tick)
        state = PcState.Offline
    }

    private fun restart() {
        handler.removeCallbacks(tick)
        if (running) ask()
        // Old values must not look current when the screen comes back.
        else if (state is PcState.Known) state = PcState.Reading
    }

    private fun ask() {
        val queue = requests ?: return
        queue.submit("pc_status", PcStatusRequest()) { outcome ->
            // The connection or the screen may be gone by now.
            if (requests !== queue || !running) return@submit
            handler.removeCallbacks(tick)
            state = when (outcome) {
                DevOutcome.Blocked -> PcState.Blocked
                is DevOutcome.Reply -> outcome.value.load?.let { PcState.Known(it) } ?: PcState.Failed
            }
            handler.postDelayed(tick, if (outcome == DevOutcome.Blocked) BLOCKED_MILLIS else MILLIS)
        }
    }

    internal companion object {
        const val GRANT = "pc.status"
        const val MILLIS = 3_000L
        const val BLOCKED_MILLIS = 15_000L
    }
}
