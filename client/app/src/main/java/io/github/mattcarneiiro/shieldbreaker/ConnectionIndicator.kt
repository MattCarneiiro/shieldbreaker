package io.github.mattcarneiiro.shieldbreaker

import android.content.res.ColorStateList
import android.view.View
import android.widget.TextView

/** What widgets mirror: the header text and color, and the latest Host uptime of a live session. */
internal data class LiveStatus(val connection: String, val color: Int, val uptimeSeconds: Long? = null)

/** Keep the live session separate from the last one-shot result. */
internal class ConnectionIndicator(private val header: TextView, private val result: TextView) {
    private val context = header.context
    private var theme = DeckTheme.ORIGINAL
    private var resultColor = R.color.secondary
    var onChange: ((LiveStatus) -> Unit)? = null
    var status = LiveStatus(context.getString(R.string.disconnected), R.color.secondary)
        private set

    fun applyTheme(theme: DeckTheme) {
        this.theme = theme
        header.setTextColor(theme.color(context, R.color.secondary))
        header.compoundDrawableTintList = ColorStateList.valueOf(theme.color(context, status.color))
        result.setTextColor(theme.color(context, resultColor))
    }

    fun reset() {
        result.visibility = View.INVISIBLE
        result.text = ""
        show(context.getString(R.string.disconnected), R.color.secondary)
    }

    /** A null transport means that no transport is in use. */
    fun session(state: ReconnectSession.State, transport: Int?) {
        val (label, color) = when (state) {
            ReconnectSession.State.CONNECTING -> R.string.connecting to R.color.secondary
            ReconnectSession.State.CONNECTED -> R.string.connected to R.color.lime
            ReconnectSession.State.RETRYING -> R.string.retrying to R.color.amber
            ReconnectSession.State.REJECTED -> R.string.rejected to R.color.amber
            ReconnectSession.State.INVALID_REPLY -> R.string.invalid_reply to R.color.amber
        }
        result.visibility = View.INVISIBLE
        result.text = ""
        val text = context.getString(label)
        show(if (transport == null) text else
            context.getString(R.string.session_status, context.getString(transport), text), color)
    }

    fun check(message: String, color: Int) {
        show(context.getString(R.string.disconnected), R.color.secondary)
        result.accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
        resultColor = color
        result.setTextColor(theme.color(context, resultColor))
        result.visibility = View.VISIBLE
        result.text = message
    }

    fun snapshot(value: HostSnapshot) {
        val seconds = value.uptimeSeconds
        // The header announces connection changes. Avoid announcing every sample.
        result.accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_NONE
        resultColor = R.color.secondary
        result.setTextColor(theme.color(context, resultColor))
        result.text = context.getString(R.string.host_uptime, seconds / 86400, seconds / 3600 % 24,
            seconds / 60 % 60, seconds % 60)
        result.visibility = View.VISIBLE
        publish(status.copy(uptimeSeconds = seconds))
    }

    private fun show(message: String, color: Int) {
        header.compoundDrawableTintList = ColorStateList.valueOf(theme.color(context, color))
        header.text = message
        publish(LiveStatus(message, color))
    }

    private fun publish(next: LiveStatus) {
        status = next
        onChange?.invoke(next)
    }
}
