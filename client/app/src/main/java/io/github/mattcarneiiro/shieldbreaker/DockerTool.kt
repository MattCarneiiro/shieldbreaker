package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import java.util.UUID

internal enum class ContainerOperation(val wire: String, val label: Int, val confirm: Int) {
    START("start", R.string.docker_start, R.string.docker_confirm_start),
    STOP("stop", R.string.docker_stop, R.string.docker_confirm_stop),
    RESTART("restart", R.string.docker_restart, R.string.docker_confirm_restart)
}

internal enum class ContainerState(val wire: String, val label: Int,
                                   val operations: List<ContainerOperation> = emptyList()) {
    CREATED("created", R.string.docker_created, listOf(ContainerOperation.START)),
    RUNNING("running", R.string.docker_running, listOf(ContainerOperation.STOP, ContainerOperation.RESTART)),
    PAUSED("paused", R.string.docker_paused),
    RESTARTING("restarting", R.string.docker_restarting),
    REMOVING("removing", R.string.docker_removing),
    EXITED("exited", R.string.docker_exited, listOf(ContainerOperation.START)),
    DEAD("dead", R.string.docker_dead),
    UNKNOWN("unknown", R.string.docker_unknown)
}

internal data class DockerContainer(val id: String, val name: String, val image: String, val state: ContainerState)

internal enum class DockerListStatus(val wire: String) { OK("ok"), UNAVAILABLE("docker_unavailable"), FAILED("failed") }

internal data class DockerList(val status: DockerListStatus, val containers: List<DockerContainer> = emptyList(),
                               val truncated: Boolean = false)

internal enum class DockerControlStatus(val wire: String, val message: Int) {
    REQUESTED("requested", R.string.docker_requested),
    NOT_FOUND("not_found", R.string.docker_not_found),
    NOT_APPLICABLE("not_applicable", R.string.docker_not_applicable),
    BUSY("busy", R.string.docker_busy),
    UNAVAILABLE("docker_unavailable", R.string.docker_unavailable),
    FAILED("failed", R.string.docker_control_failed)
}

private val CONTAINER_ID = Regex("[0-9a-f]{12}")

internal class DockerListRequest(id: UUID = UUID.randomUUID()) :
    DevRequest<DockerList>("docker_list", maxReplyBytes = 4096, id = id) {

    override fun read(status: String, data: Map<String, Any?>?): DockerList? {
        val code = DockerListStatus.entries.find { it.wire == status } ?: return null
        if (code != DockerListStatus.OK) return if (data == null) DockerList(code) else null
        if (data == null || data.keys != setOf("containers", "truncated")) return null
        val truncated = data["truncated"] as? Boolean ?: return null
        val entries = data["containers"] as? List<*> ?: return null
        if (entries.size > MAX_ENTRIES) return null
        val containers = entries.map { container(it) ?: return null }
        if (containers.distinctBy { it.id }.size != containers.size) return null
        return DockerList(code, containers, truncated)
    }

    private fun container(entry: Any?): DockerContainer? {
        val fields = entry as? Map<*, *> ?: return null
        if (fields.keys != setOf("id", "name", "image", "state")) return null
        val id = (fields["id"] as? String)?.takeIf(CONTAINER_ID::matches) ?: return null
        val name = text(fields["name"], 64)?.takeUnless { it.startsWith('/') } ?: return null
        val image = text(fields["image"], 96) ?: return null
        val state = ContainerState.entries.find { it.wire == fields["state"] } ?: return null
        return DockerContainer(id, name, image, state)
    }

    private fun text(value: Any?, max: Int) =
        (value as? String)?.takeIf { it.length in 1..max && it.none(Char::isISOControl) }

    private companion object {
        const val MAX_ENTRIES = 24
    }
}

/** Asks the Host to change one container that its last list contained. Send it once and never resend it. */
internal class DockerControlRequest(container: String, operation: ContainerOperation, id: UUID = UUID.randomUUID()) :
    DevRequest<DockerControlStatus>("docker_control",
        mapOf("container" to container, "operation" to operation.wire), id = id) {

    init {
        require(CONTAINER_ID.matches(container))
    }

    override fun read(status: String, data: Map<String, Any?>?): DockerControlStatus? =
        if (data == null) DockerControlStatus.entries.find { it.wire == status } else null
}

/** Developer menu entry that lists the containers on the PC and starts, stops or restarts one of them. */
internal object DockerTool : DevTool {
    override val label = R.string.docker_containers

    override fun open(menu: DevMenu) {
        menu.submit(DockerListRequest()) { show(menu, it) }
    }

    private fun show(menu: DevMenu, list: DockerList) {
        val context = menu.context
        val dialog = AlertDialog.Builder(context)
            .setTitle(if (list.truncated) R.string.docker_partial else R.string.docker_containers)
            .setNeutralButton(R.string.docker_refresh) { _, _ -> open(menu) }
            .setPositiveButton(android.R.string.ok, null)
        when {
            list.status == DockerListStatus.UNAVAILABLE -> dialog.setMessage(R.string.docker_unavailable)
            list.status == DockerListStatus.FAILED -> dialog.setMessage(R.string.docker_failed)
            list.containers.isEmpty() -> dialog.setMessage(R.string.docker_empty)
            else -> {
                val rows = list.containers.map {
                    context.getString(R.string.docker_row, it.name, it.image, context.getString(it.state.label))
                }
                dialog.setItems(rows.toTypedArray()) { _, index -> details(menu, list, list.containers[index]) }
            }
        }
        menu.show(dialog)
    }

    private fun details(menu: DevMenu, list: DockerList, container: DockerContainer) {
        val context = menu.context
        val operations = container.state.operations
        var message = context.getString(R.string.docker_details, container.image,
            context.getString(container.state.label), container.id)
        if (operations.isEmpty()) message += "\n\n" + context.getString(R.string.docker_no_actions)
        val dialog = AlertDialog.Builder(context)
            .setTitle(container.name)
            .setMessage(message)
            .setNegativeButton(R.string.docker_back) { _, _ -> show(menu, list) }
        operations.getOrNull(0)?.let { operation ->
            dialog.setPositiveButton(operation.label) { _, _ -> confirm(menu, list, container, operation) }
        }
        operations.getOrNull(1)?.let { operation ->
            dialog.setNeutralButton(operation.label) { _, _ -> confirm(menu, list, container, operation) }
        }
        menu.show(dialog)
    }

    private fun confirm(menu: DevMenu, list: DockerList, container: DockerContainer, operation: ContainerOperation) {
        val context = menu.context
        menu.show(AlertDialog.Builder(context)
            .setTitle(R.string.docker_containers)
            .setMessage(context.getString(operation.confirm, container.name))
            .setNegativeButton(android.R.string.cancel) { _, _ -> details(menu, list, container) }
            .setPositiveButton(operation.label) { _, _ ->
                menu.submit(DockerControlRequest(container.id, operation)) { report(menu, container, operation, it) }
            })
    }

    private fun report(menu: DevMenu, container: DockerContainer, operation: ContainerOperation,
                       status: DockerControlStatus) {
        val context = menu.context
        val message = if (status == DockerControlStatus.REQUESTED) {
            context.getString(status.message, context.getString(operation.label), container.name)
        } else context.getString(status.message)
        menu.show(AlertDialog.Builder(context)
            .setTitle(container.name)
            .setMessage(message)
            .setNeutralButton(R.string.docker_refresh) { _, _ -> open(menu) }
            .setPositiveButton(android.R.string.ok, null))
    }
}
