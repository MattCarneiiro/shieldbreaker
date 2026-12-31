package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.widget.Button

/** The project that this socket has selected, and the way to select another one. */
internal interface ProjectSelector {
    /** Null without a selection. */
    val current: String?

    /**
     * Selects a project. Done receives false when the PC refuses it, and is never called after a lost connection.
     * Returns false when nothing was sent.
     */
    fun select(name: String, done: (Boolean) -> Unit): Boolean
}

/** Main-thread project controls. The Host is the source of truth for the current selection. */
internal class ProjectPicker(private val button: Button) : ProjectSelector {
    private val context = button.context
    override var current: String? = null
        private set
    private var onSelected: ((Boolean) -> Unit)? = null

    /** The selection that the user made or cleared, to select it again in a later session. */
    var onRemember: (String?) -> Unit = {}

    /** What Git said last about the selected project. */
    var git: GitSummary? = null
        private set

    /** Asks for the Git status of each new selection and shows no dialog for it. */
    var glances = false

    /** Called when the user closes the list of projects without choosing one. */
    var onCancel: () -> Unit = {}

    /** Called when the project, its Git status or the connection changes. */
    var onChange: () -> Unit = {}

    val connected get() = requests != null
    private var quiet = false
    // The user's tap during a quiet question. It goes out right after it.
    private var next: ProjectCommand? = null

    /** Opens the changed files of a project from its Git status. */
    var onViewChanges: (String) -> Unit = {}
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
        current = null
        git = null
        quiet = false
        next = null
        onSelected = null
        button.contentDescription = null
        updateButton()
    }

    override fun select(name: String, done: (Boolean) -> Unit): Boolean {
        if (!send(ProjectCommand.Select(name))) return false
        onSelected = done
        return true
    }

    fun showGitStatus() {
        send(ProjectCommand.GitStatus)
    }

    /** Refreshes the Git line without a dialog. */
    fun glance() {
        if (current == null || pending != null || requests?.submit(ProjectCommand.GitStatus) != true) return
        pending = ProjectCommand.GitStatus
        quiet = true
    }

    fun choose() {
        send(ProjectCommand.ListAvailable)
    }

    fun receive(reply: ProjectReply) {
        if (pending == null || pending == ProjectCommand.GitStatus || requests == null) return
        pending = null
        if (current != reply.selected) git = null
        current = reply.selected
        button.contentDescription = reply.selected?.let { context.getString(R.string.project_current, it) }
        updateButton()
        val selected = onSelected
        onSelected = null
        selected?.invoke(reply.status == ProjectStatus.SELECTED)
        if (reply.status == ProjectStatus.SELECTED || reply.status == ProjectStatus.CLEARED)
            onRemember(reply.selected)
        when (reply.status) {
            ProjectStatus.LISTED -> show(reply)
            ProjectStatus.SELECTED -> notify(context.getString(R.string.project_selected, reply.selected))
            ProjectStatus.CLEARED -> notify(context.getString(R.string.project_cleared))
            ProjectStatus.UNAVAILABLE -> notify(context.getString(R.string.project_unavailable))
        }
        if (glances && reply.status != ProjectStatus.LISTED) glance()
    }

    fun receiveGit(reply: GitStatusReply) {
        if (pending != ProjectCommand.GitStatus || requests == null) return
        pending = null
        updateButton()
        if (reply.status == GitStatusCode.NO_PROJECT) {
            current = null
            button.contentDescription = null
        }
        val summary = reply.summary
        git = summary
        onChange()
        if (quiet) {
            quiet = false
            next?.let {
                next = null
                send(it)
            }
            return
        }
        val message = if (summary == null) {
            context.getString(when (reply.status) {
                GitStatusCode.NO_PROJECT -> R.string.git_no_project
                GitStatusCode.NOT_REPOSITORY -> R.string.git_not_repository
                GitStatusCode.GIT_UNAVAILABLE -> R.string.git_unavailable
                else -> R.string.git_failed
            })
        } else {
            val branch = when {
                summary.branch == null -> context.getString(R.string.git_detached)
                summary.initial -> context.getString(R.string.git_initial, summary.branch)
                else -> context.getString(R.string.git_branch, summary.branch)
            }
            val detail = if (summary.staged == 0 && summary.modified == 0 && summary.untracked == 0 && summary.conflicts == 0) {
                context.getString(R.string.git_clean)
            } else {
                context.getString(R.string.git_counts, summary.staged, summary.modified, summary.untracked, summary.conflicts)
            }
            "$branch\n\n$detail"
        }
        val builder = GlassDialog(context)
            .setTitle(summary?.let { context.getString(R.string.git_project, it.project) } ?: context.getString(R.string.git_status))
            .setMessage(message)
            .setNeutralButton(R.string.git_refresh) { _, _ -> send(ProjectCommand.GitStatus) }
            .setPositiveButton(android.R.string.ok, null)
        if (summary != null && summary.staged + summary.modified > 0)
            builder.setNegativeButton(R.string.git_view_changes) { _, _ -> onViewChanges(summary.project) }
        dialog = builder.show()
    }

    private fun show(reply: ProjectReply) {
        val menu = GlassDialog(context).setTitle(R.string.projects)
        if (reply.names.isEmpty()) menu.setMessage(R.string.projects_empty)
        else menu.setSingleChoiceItems(reply.names.toTypedArray(), reply.names.indexOf(reply.selected)) { picker, index ->
            picker.dismiss()
            send(ProjectCommand.Select(reply.names[index]))
        }
        if (reply.selected != null) {
            menu.setNeutralButton(R.string.project_clear) { _, _ -> send(ProjectCommand.Clear) }
            menu.setPositiveButton(R.string.git_status) { _, _ -> send(ProjectCommand.GitStatus) }
        }
        dialog = menu.setNegativeButton(android.R.string.cancel) { _, _ -> onCancel() }
            .setOnCancelListener { onCancel() }.show()
    }

    private fun send(command: ProjectCommand): Boolean {
        if (quiet && requests != null) {
            next = command
            return true
        }
        if (pending != null || requests?.submit(command) != true) return false
        pending = command
        updateButton()
        return true
    }

    private fun updateButton() {
        button.isEnabled = requests != null && pending == null
        button.setText(if (pending == null) R.string.projects_choose else R.string.projects_wait)
        onChange()
    }

    private fun notify(message: String) {
        Look.toast(context, message)
    }
}
