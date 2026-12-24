package io.github.mattcarneiiro.shieldbreaker

import android.content.res.ColorStateList
import android.view.View
import android.widget.TextView

/** Keep the live session separate from the last one-shot result. */
internal class ConnectionIndicator(private val header: TextView, private val result: TextView) {
    private val context = header.context

    fun reset() {
        result.visibility = View.INVISIBLE
        result.text = ""
        show(context.getString(R.string.disconnected), R.color.secondary)
    }

    fun session(state: ReconnectSession.State, transport: Int) {
        val (label, color) = when (state) {
            ReconnectSession.State.CONNECTING -> R.string.connecting to R.color.secondary
            ReconnectSession.State.CONNECTED -> R.string.connected to R.color.lime
            ReconnectSession.State.RETRYING -> R.string.retrying to R.color.amber
            ReconnectSession.State.REJECTED -> R.string.rejected to R.color.amber
            ReconnectSession.State.INVALID_REPLY -> R.string.invalid_reply to R.color.amber
        }
        result.visibility = View.INVISIBLE
        result.text = ""
        show(context.getString(R.string.session_status, context.getString(transport), context.getString(label)), color)
    }

    fun check(message: String, color: Int) {
        show(context.getString(R.string.disconnected), R.color.secondary)
        result.accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
        result.setTextColor(context.getColor(color))
        result.visibility = View.VISIBLE
        result.text = message
    }

    fun snapshot(value: HostSnapshot) {
        val seconds = value.uptimeSeconds
        // The header announces connection changes. Avoid announcing every sample.
        result.accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_NONE
        result.setTextColor(context.getColor(R.color.secondary))
        result.text = context.getString(R.string.host_uptime, seconds / 86400, seconds / 3600 % 24,
            seconds / 60 % 60, seconds % 60)
        result.visibility = View.VISIBLE
    }

    private fun show(message: String, color: Int) {
        header.compoundDrawableTintList = ColorStateList.valueOf(context.getColor(color))
        header.text = message
    }
}
