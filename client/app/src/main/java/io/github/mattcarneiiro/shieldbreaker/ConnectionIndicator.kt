package io.github.mattcarneiiro.shieldbreaker

import android.animation.ValueAnimator
import android.content.res.ColorStateList
import android.view.View
import android.widget.TextView

/** What widgets mirror: the header text and color, and the latest Host uptime of a live session. */
internal data class LiveStatus(val connection: String, val color: Int, val uptimeSeconds: Long? = null)

/** Keep the live session separate from the last one-shot result. */
internal class ConnectionIndicator(private val header: TextView, private val result: TextView) {
    private val context = header.context
    private var pulse: ValueAnimator? = null
    private var resultColor = R.color.ink_soft
    var onChange: ((LiveStatus) -> Unit)? = null
    var status = LiveStatus(context.getString(R.string.disconnected), R.color.ink_soft)
        private set

    fun applyTheme() {
        header.setTextColor(context.role(R.color.ink_soft))
        header.compoundDrawableTintList = ColorStateList.valueOf(context.role(status.color))
        result.setTextColor(context.role(resultColor))
    }

    /** The light beats while the app looks for the PC, for a while only, so that a forgotten tablet can rest. */
    private fun beat(on: Boolean) {
        pulse?.cancel()
        pulse = null
        val light = header.compoundDrawablesRelative[0] ?: return
        light.alpha = 255
        if (!on || !header.isShown) return
        pulse = ValueAnimator.ofInt(255, 70).apply {
            duration = 520
            repeatMode = ValueAnimator.REVERSE
            repeatCount = MAX_BEATS
            addUpdateListener { light.alpha = it.animatedValue as Int }
            start()
        }
    }

    fun reset() {
        result.visibility = View.INVISIBLE
        result.text = ""
        show(context.getString(R.string.disconnected), R.color.ink_soft)
    }

    /** A null transport means that no transport is in use. */
    fun session(state: ReconnectSession.State, transport: Int?) {
        val (label, color) = when (state) {
            ReconnectSession.State.CONNECTING -> R.string.connecting to R.color.ink_soft
            ReconnectSession.State.CONNECTED -> R.string.connected to R.color.light
            ReconnectSession.State.RETRYING -> R.string.retrying to R.color.heat
            ReconnectSession.State.REJECTED -> R.string.rejected to R.color.heat
            ReconnectSession.State.INVALID_REPLY -> R.string.invalid_reply to R.color.heat
        }
        result.visibility = View.INVISIBLE
        result.text = ""
        val text = context.getString(label)
        show(if (transport == null) text else
            context.getString(R.string.session_status, context.getString(transport), text), color)
        beat(state == ReconnectSession.State.CONNECTING || state == ReconnectSession.State.RETRYING)
    }

    fun check(message: String, color: Int) {
        show(context.getString(R.string.disconnected), R.color.ink_soft)
        result.accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
        resultColor = color
        result.setTextColor(context.role(resultColor))
        result.visibility = View.VISIBLE
        result.text = message
    }

    fun snapshot(value: HostSnapshot) {
        val seconds = value.uptimeSeconds
        // The header announces connection changes. Avoid announcing every sample.
        result.accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_NONE
        resultColor = R.color.ink_soft
        result.setTextColor(context.role(resultColor))
        result.text = context.getString(R.string.host_uptime, seconds / 86400, seconds / 3600 % 24,
            seconds / 60 % 60, seconds % 60)
        result.visibility = View.VISIBLE
        publish(status.copy(uptimeSeconds = seconds))
    }

    private fun show(message: String, color: Int) {
        beat(false)
        header.compoundDrawableTintList = ColorStateList.valueOf(context.role(color))
        header.text = message
        publish(LiveStatus(message, color))
    }

    private fun publish(next: LiveStatus) {
        status = next
        onChange?.invoke(next)
    }

    private companion object {
        const val MAX_BEATS = 59
    }
}
