package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.view.View
import android.widget.Button
import android.widget.TextView

/** Main-thread controls for the current socket only. Local pads remain independent. */
internal class RemotePanel(activity: Activity) {
    private val diagnostics = activity.findViewById<View>(R.id.diagnostics)
    private val pairing = activity.findViewById<View>(R.id.pairing_controls)
    private val controls = activity.findViewById<View>(R.id.remote_controls)
    private val result = activity.findViewById<TextView>(R.id.action_result)
    private val buttons = mapOf(
        RemoteAction.INCREMENT to activity.findViewById<Button>(R.id.increment_pc),
        RemoteAction.RESET to activity.findViewById<Button>(R.id.reset_pc_counter)
    )
    private var current: RemoteActions? = null
    private var pending: RemoteAction? = null
    private var uncertain = false

    init {
        buttons.forEach { (action, button) ->
            button.setOnClickListener {
                if (pending == null && current?.submit(action) == true) {
                    pending = action
                    uncertain = false
                    enable(false)
                    result.setText(R.string.pc_pending)
                }
            }
        }
        detach()
    }

    fun attach(actions: RemoteActions) {
        current = actions
        diagnostics.visibility = View.GONE
        pairing.visibility = View.GONE
        controls.visibility = View.VISIBLE
        result.visibility = View.VISIBLE
        if (!uncertain) result.setText(R.string.pc_ready)
        enable(true)
    }

    fun complete(status: ActionStatus) {
        val label = buttons[pending]?.text ?: return
        val message = when (status) {
            ActionStatus.EXECUTED -> R.string.pc_executed
            ActionStatus.DENIED -> R.string.pc_denied
            ActionStatus.DUPLICATE -> R.string.pc_duplicate
            ActionStatus.LIMIT -> R.string.pc_limit
        }
        result.text = result.context.getString(message, label)
        pending = null
        enable(true)
    }

    fun detach() {
        current = null
        if (pending != null) uncertain = true
        pending = null
        enable(false)
        controls.visibility = View.GONE
        diagnostics.visibility = View.VISIBLE
        pairing.visibility = View.VISIBLE
        result.visibility = if (uncertain) View.VISIBLE else View.GONE
        if (uncertain) result.setText(R.string.pc_unknown)
    }

    private fun enable(enabled: Boolean) {
        buttons.values.forEach {
            it.isEnabled = enabled
            it.alpha = if (enabled) 1f else 0.5f
        }
    }
}
