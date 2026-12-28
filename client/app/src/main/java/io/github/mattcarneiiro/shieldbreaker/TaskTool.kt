package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.content.Context

/** Lists the commands of one kind, confirms one, starts it and shows its result on request. */
internal class TaskTool(private val kind: TaskKind) : DevTool {
    override val label get() = kind.menuLabel

    override fun open(menu: DevMenu) {
        menu.submit(TaskListRequest()) { showList(menu, it) }
    }

    private fun showList(menu: DevMenu, reply: TaskListReply) {
        val project = reply.project ?: return tell(menu, R.string.task_no_project)
        val names = reply.tasks.filter { it.kind == kind }.map { it.name }
        val list = AlertDialog.Builder(menu.context)
            .setTitle(menu.context.getString(kind.listTitle, project))
            .setNegativeButton(android.R.string.cancel, null)
        if (names.isEmpty()) list.setMessage(kind.empty)
        else list.setItems(names.toTypedArray()) { _, index -> confirm(menu, project, names[index]) }
        reply.last?.takeIf { it.kind == kind }?.let { last ->
            list.setNeutralButton(R.string.task_status) { _, _ -> showStatus(menu, project, last.name, last) }
        }
        menu.show(list)
    }

    private fun confirm(menu: DevMenu, project: String, name: String) {
        menu.show(AlertDialog.Builder(menu.context)
            .setTitle(kind.confirmTitle)
            .setMessage(menu.context.getString(R.string.task_confirm, name, project))
            .setPositiveButton(R.string.task_run) { _, _ -> run(menu, project, name) }
            .setNegativeButton(android.R.string.cancel, null))
    }

    private fun run(menu: DevMenu, project: String, name: String) {
        menu.submit(TaskRunRequest(kind, name)) { status ->
            when (status) {
                RunStatus.STARTED -> refresh(menu, project, name)
                RunStatus.NO_PROJECT -> tell(menu, R.string.task_no_project)
                RunStatus.NOT_FOUND -> tell(menu, kind.notFound)
                RunStatus.BUSY -> tell(menu, R.string.task_busy)
                RunStatus.FAILED -> tell(menu, R.string.task_not_started)
            }
        }
    }

    private fun refresh(menu: DevMenu, project: String, name: String) {
        menu.submit(TaskListRequest()) { reply ->
            val last = reply.last?.takeIf { reply.project == project && it.kind == kind && it.name == name }
            showStatus(menu, project, name, last)
        }
    }

    private fun showStatus(menu: DevMenu, project: String, name: String, last: LastRun?) {
        val dialog = AlertDialog.Builder(menu.context)
            .setTitle(menu.context.getString(R.string.task_status_title, name, project))
            .setMessage(describe(menu, last))
            .setPositiveButton(android.R.string.ok, null)
        if (last != null) {
            dialog.setNeutralButton(R.string.task_refresh) { _, _ -> refresh(menu, project, name) }
            dialog.setNegativeButton(R.string.log_open) { _, _ -> LogTool.open(menu) }
        }
        menu.show(dialog)
    }

    private fun describe(menu: DevMenu, last: LastRun?): String {
        val context = menu.context
        if (last == null) return context.getString(R.string.task_gone)
        return "${last.describe(context)}\n\n${context.getString(R.string.task_output_hint)}"
    }

    private fun tell(menu: DevMenu, message: Int) {
        menu.show(AlertDialog.Builder(menu.context).setTitle(kind.menuLabel).setMessage(message)
            .setPositiveButton(android.R.string.ok, null))
    }
}

/** The state in words, with the exit code and the duration. */
internal fun LastRun.describe(context: Context): String {
    val time = if (seconds < 60) context.getString(R.string.task_seconds, seconds)
        else context.getString(R.string.task_minutes, seconds / 60, seconds % 60)
    return when (state) {
        RunState.RUNNING -> context.getString(R.string.task_running, time)
        RunState.SUCCEEDED -> context.getString(kind.succeeded, exitCode, time)
        RunState.FAILED -> context.getString(kind.failed, exitCode, time)
        RunState.TIMED_OUT -> context.getString(R.string.task_timed_out, time)
        RunState.STOPPED -> context.getString(R.string.task_stopped, time)
    }
}
