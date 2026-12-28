package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.widget.Button
import android.widget.Toast

/** Main-thread project controls. The Host is the source of truth for the current selection. */
internal class ProjectPicker(private val button: Button) {
    private val context = button.context
    private var requests: ProjectRequests? = null
    private var pending: ProjectCommand? = null
    private var dialog: AlertDialog? = null

    init {
        button.setOnClickListener { send(ProjectCommand.ListAvailable) }
        detach()
    }

    fun attach(requests: ProjectRequests) {
        this.requests = requests
        updateButton()
    }

    fun detach() {
        dialog?.dismiss()
        dialog = null
        requests = null
        pending = null
        button.contentDescription = null
        updateButton()
    }

    fun receive(reply: ProjectReply) {
        if (pending == null || requests == null) return
        pending = null
        button.contentDescription = reply.selected?.let { context.getString(R.string.project_current, it) }
        updateButton()
        when (reply.status) {
            ProjectStatus.LISTED -> show(reply)
            ProjectStatus.SELECTED -> notify(context.getString(R.string.project_selected, reply.selected))
            ProjectStatus.CLEARED -> notify(context.getString(R.string.project_cleared))
            ProjectStatus.UNAVAILABLE -> notify(context.getString(R.string.project_unavailable))
        }
    }

    private fun show(reply: ProjectReply) {
        val menu = AlertDialog.Builder(context).setTitle(R.string.projects)
        if (reply.names.isEmpty()) menu.setMessage(R.string.projects_empty)
        else menu.setSingleChoiceItems(reply.names.toTypedArray(), reply.names.indexOf(reply.selected)) { picker, index ->
            picker.dismiss()
            send(ProjectCommand.Select(reply.names[index]))
        }
        if (reply.selected != null) menu.setNeutralButton(R.string.project_clear) { _, _ -> send(ProjectCommand.Clear) }
        dialog = menu.setNegativeButton(android.R.string.cancel, null).show()
    }

    private fun send(command: ProjectCommand) {
        if (pending != null || requests?.submit(command) != true) return
        pending = command
        updateButton()
    }

    private fun updateButton() {
        button.isEnabled = requests != null && pending == null
        button.alpha = if (button.isEnabled) 1f else 0.55f
        button.setText(if (pending == null) R.string.projects else R.string.projects_wait)
    }

    private fun notify(message: String) {
        Toast.makeText(context, message, Toast.LENGTH_SHORT).show()
    }
}
