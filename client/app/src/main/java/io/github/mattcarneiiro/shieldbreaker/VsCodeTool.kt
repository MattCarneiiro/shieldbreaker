package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.widget.Toast
import java.util.UUID

internal enum class VsCodeStatus(val wire: String) {
    OPENED("opened"), NO_PROJECT("no_project"), UNAVAILABLE("vscode_unavailable"), FAILED("failed")
}

/** The project name is present only when VS Code was started. */
internal data class VsCodeReply(val status: VsCodeStatus, val project: String? = null)

/** Asks the Host to open the session's selected project. It carries no name, path or argument. */
internal class VsCodeRequest(id: UUID = UUID.randomUUID()) : DevRequest<VsCodeReply>("vscode_open", id = id) {
    override fun read(status: String, data: Map<String, Any?>?): VsCodeReply? {
        val result = VsCodeStatus.entries.find { it.wire == status } ?: return null
        if (result != VsCodeStatus.OPENED) return if (data == null) VsCodeReply(result) else null
        if (data?.keys != setOf("project")) return null
        val project = (data["project"] as? String)?.takeIf(::validProjectName) ?: return null
        return VsCodeReply(result, project)
    }
}

internal object VsCodeTool : DevTool {
    override val label = R.string.vscode_open

    override fun open(menu: DevMenu) {
        menu.submit(VsCodeRequest()) { show(menu, it) }
    }

    /** A success is a short notice. A refusal stays on screen until the user reads it. */
    fun show(menu: DevMenu, reply: VsCodeReply) {
        val message = when (reply.status) {
            VsCodeStatus.OPENED -> {
                Toast.makeText(menu.context, menu.context.getString(R.string.vscode_opened, reply.project),
                    Toast.LENGTH_SHORT).show()
                return
            }
            VsCodeStatus.NO_PROJECT -> R.string.vscode_no_project
            VsCodeStatus.UNAVAILABLE -> R.string.vscode_unavailable
            VsCodeStatus.FAILED -> R.string.vscode_failed
        }
        menu.show(AlertDialog.Builder(menu.context).setTitle(R.string.vscode_open).setMessage(message)
            .setPositiveButton(android.R.string.ok, null))
    }
}
