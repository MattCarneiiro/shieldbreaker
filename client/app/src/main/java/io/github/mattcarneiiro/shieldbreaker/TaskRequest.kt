package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID

/** What a configured command is for. Each kind has its own run request, grant and wording. */
internal enum class TaskKind(
    val wire: String, val runType: String, val menuLabel: Int, val listTitle: Int, val empty: Int,
    val confirmTitle: Int, val succeeded: Int, val failed: Int, val notFound: Int
) {
    TASK("task", "tasks_run", R.string.task_menu, R.string.task_list_title, R.string.task_empty,
        R.string.task_confirm_title, R.string.task_succeeded, R.string.task_failed, R.string.task_not_found),
    TEST("test", "tests_run", R.string.test_menu, R.string.test_list_title, R.string.test_empty,
        R.string.test_confirm_title, R.string.test_passed, R.string.test_failed, R.string.test_not_found),
    BUILD("build", "builds_run", R.string.build_menu, R.string.build_list_title, R.string.build_empty,
        R.string.build_confirm_title, R.string.build_passed, R.string.build_failed, R.string.build_not_found)
}

internal enum class RunState(val wire: String) {
    RUNNING("running"), SUCCEEDED("succeeded"), FAILED("failed"), TIMED_OUT("timed_out"), STOPPED("stopped")
}

internal data class TaskEntry(val name: String, val kind: TaskKind)

/** The latest run in the selected project. The exit code is null unless the process exited by itself. */
internal data class LastRun(val name: String, val kind: TaskKind, val state: RunState, val exitCode: Int?,
                            val seconds: Long)

/** A null project means that no project is selected on this socket. */
internal data class TaskListReply(val project: String?, val tasks: List<TaskEntry> = emptyList(),
                                  val last: LastRun? = null)

internal class TaskListRequest(id: UUID = UUID.randomUUID()) :
    DevRequest<TaskListReply>("tasks_list", maxReplyBytes = MAX_REPLY_BYTES, id = id) {

    override fun read(status: String, data: Map<String, Any?>?): TaskListReply? {
        if (status == "no_project") return if (data == null) TaskListReply(null) else null
        if (status != "ok" || data == null || data.keys != setOf("project", "tasks", "last")) return null
        val project = name(data["project"]) ?: return null
        val items = data["tasks"] as? List<*> ?: return null
        if (items.size > MAX_TASKS) return null
        val tasks = items.map { entry(it) ?: return null }
        if (tasks.distinctBy { it.name }.size != tasks.size) return null
        val last = data["last"]?.let { readRun(it) ?: return null }
        return TaskListReply(project, tasks, last)
    }

    private fun entry(value: Any?): TaskEntry? {
        val map = value as? Map<*, *> ?: return null
        if (map.keys != setOf("name", "kind")) return null
        return TaskEntry(name(map["name"]) ?: return null, kind(map["kind"]) ?: return null)
    }

    companion object {
        const val MAX_REPLY_BYTES = 4096
        const val MAX_TASKS = 8
    }
}

/** Reads the result object that the task list and the output reply share. */
internal fun readRun(value: Any?): LastRun? {
    val map = value as? Map<*, *> ?: return null
    if (map.keys != setOf("name", "kind", "state", "exitCode", "seconds")) return null
    val state = RunState.entries.find { it.wire == map["state"] } ?: return null
    val exit = map["exitCode"]?.let { code ->
        (code as? Long)?.takeIf { it in Int.MIN_VALUE..Int.MAX_VALUE }?.toInt() ?: return null
    }
    val consistent = when (state) {
        RunState.SUCCEEDED -> exit == 0
        RunState.FAILED -> exit != null && exit != 0
        else -> exit == null
    }
    val seconds = (map["seconds"] as? Long)?.takeIf { it in 0..Int.MAX_VALUE } ?: return null
    if (!consistent) return null
    return LastRun(name(map["name"]) ?: return null, kind(map["kind"]) ?: return null, state, exit, seconds)
}

private fun name(value: Any?) = (value as? String)?.takeIf(::validProjectName)
private fun kind(value: Any?) = TaskKind.entries.find { it.wire == value }

internal enum class RunStatus(val wire: String) {
    STARTED("started"), NO_PROJECT("no_project"), NOT_FOUND("not_found"), BUSY("busy"), FAILED("failed")
}

/** Changes the PC, so a sent request is never repeated. */
internal class TaskRunRequest(kind: TaskKind, task: String, id: UUID = UUID.randomUUID()) :
    DevRequest<RunStatus>(kind.runType, mapOf("task" to task), id = id) {

    override fun read(status: String, data: Map<String, Any?>?): RunStatus? =
        if (data == null) RunStatus.entries.find { it.wire == status } else null
}
