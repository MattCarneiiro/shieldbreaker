package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.content.Context
import java.util.UUID

internal enum class ContainerState(val wire: String, val label: Int) {
    CREATED("created", R.string.docker_created),
    RUNNING("running", R.string.docker_running),
    PAUSED("paused", R.string.docker_paused),
    RESTARTING("restarting", R.string.docker_restarting),
    REMOVING("removing", R.string.docker_removing),
    EXITED("exited", R.string.docker_exited),
    DEAD("dead", R.string.docker_dead),
    UNKNOWN("unknown", R.string.docker_unknown)
}

internal data class DockerContainer(val id: String, val name: String, val image: String, val state: ContainerState)

internal enum class DockerListStatus(val wire: String) { OK("ok"), UNAVAILABLE("docker_unavailable"), FAILED("failed") }

internal data class DockerList(val status: DockerListStatus, val containers: List<DockerContainer> = emptyList(),
                               val truncated: Boolean = false)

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
        val id = (fields["id"] as? String)?.takeIf(ID::matches) ?: return null
        val name = text(fields["name"], 64)?.takeUnless { it.startsWith('/') } ?: return null
        val image = text(fields["image"], 96) ?: return null
        val state = ContainerState.entries.find { it.wire == fields["state"] } ?: return null
        return DockerContainer(id, name, image, state)
    }

    private fun text(value: Any?, max: Int) =
        (value as? String)?.takeIf { it.length in 1..max && it.none(Char::isISOControl) }

    private companion object {
        const val MAX_ENTRIES = 24
        val ID = Regex("[0-9a-f]{12}")
    }
}

/** Developer menu entry that lists the containers of the Docker Engine on the PC. */
internal object DockerTool : DevTool {
    override val label = R.string.docker_containers

    override fun open(menu: DevMenu) {
        menu.submit(DockerListRequest()) { show(menu, it) }
    }

    private fun show(menu: DevMenu, list: DockerList) {
        val context = menu.context
        val message = when (list.status) {
            DockerListStatus.UNAVAILABLE -> context.getString(R.string.docker_unavailable)
            DockerListStatus.FAILED -> context.getString(R.string.docker_failed)
            DockerListStatus.OK -> describe(context, list)
        }
        menu.show(AlertDialog.Builder(context)
            .setTitle(R.string.docker_containers)
            .setMessage(message)
            .setNeutralButton(R.string.docker_refresh) { _, _ -> open(menu) }
            .setPositiveButton(android.R.string.ok, null))
    }

    private fun describe(context: Context, list: DockerList): String {
        val rows = if (list.containers.isEmpty() && !list.truncated) listOf(context.getString(R.string.docker_empty))
        else list.containers.map {
            context.getString(R.string.docker_row, it.name, it.image, context.getString(it.state.label))
        }
        val notice = if (list.truncated) listOf(context.getString(R.string.docker_truncated, list.containers.size))
        else emptyList()
        return (notice + rows).joinToString("\n\n")
    }
}
