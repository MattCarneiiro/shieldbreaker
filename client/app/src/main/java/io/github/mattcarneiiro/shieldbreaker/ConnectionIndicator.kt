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
        }
        result.visibility = View.INVISIBLE
        result.text = ""
        show(context.getString(R.string.session_status, context.getString(transport), context.getString(label)), color)
    }

    fun check(message: String, color: Int) {
        show(context.getString(R.string.disconnected), R.color.secondary)
        result.setTextColor(context.getColor(color))
        result.visibility = View.VISIBLE
        result.text = message
    }

    private fun show(message: String, color: Int) {
        header.compoundDrawableTintList = ColorStateList.valueOf(context.getColor(color))
        header.text = message
    }
}
