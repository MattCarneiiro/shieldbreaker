package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog

/** Developer menu entry that lists the PC's WSL distributions and opens a terminal for one of them. */
internal object WslTool : DevTool {
    override val label = R.string.wsl

    override fun open(menu: DevMenu) {
        menu.submit(WslListRequest()) { show(menu, it) }
    }

    private fun show(menu: DevMenu, list: WslList) {
        val dialog = AlertDialog.Builder(menu.context)
            .setTitle(if (list.truncated) R.string.wsl_partial else R.string.wsl)
            .setNeutralButton(R.string.wsl_refresh) { _, _ -> open(menu) }
            .setPositiveButton(android.R.string.ok, null)
        when {
            list.status == WslListStatus.UNAVAILABLE -> dialog.setMessage(R.string.wsl_unavailable)
            list.status == WslListStatus.FAILED -> dialog.setMessage(R.string.wsl_list_failed)
            list.distributions.isEmpty() -> dialog.setMessage(R.string.wsl_empty)
            else -> dialog.setItems(list.distributions.map { describe(menu, it) }.toTypedArray()) { _, index ->
                confirm(menu, list.distributions[index].name)
            }
        }
        menu.show(dialog)
    }

    private fun describe(menu: DevMenu, distribution: WslDistribution): String {
        val context = menu.context
        val state = context.getString(if (distribution.running) R.string.wsl_running else R.string.wsl_stopped)
        val text = context.getString(R.string.wsl_entry, distribution.name, state, distribution.version)
        return if (distribution.isDefault) context.getString(R.string.wsl_entry_default, text) else text
    }

    private fun confirm(menu: DevMenu, name: String) {
        menu.show(AlertDialog.Builder(menu.context)
            .setTitle(menu.context.getString(R.string.wsl_confirm_title, name))
            .setMessage(R.string.wsl_confirm)
            .setNegativeButton(android.R.string.cancel, null)
            .setPositiveButton(R.string.wsl_open) { _, _ ->
                menu.submit(WslOpenRequest(name)) { result(menu, name, it) }
            })
    }

    private fun result(menu: DevMenu, name: String, reply: WslOpened) {
        val context = menu.context
        val message = when (reply.status) {
            WslOpenStatus.OPENED -> reply.project?.let { context.getString(R.string.wsl_opened_project, name, it) }
                ?: context.getString(R.string.wsl_opened_home, name)
            WslOpenStatus.NOT_FOUND -> context.getString(R.string.wsl_not_found)
            WslOpenStatus.UNAVAILABLE -> context.getString(R.string.wsl_unavailable)
            WslOpenStatus.FAILED -> context.getString(R.string.wsl_open_failed)
        }
        menu.show(AlertDialog.Builder(context).setTitle(R.string.wsl).setMessage(message)
            .setPositiveButton(android.R.string.ok, null))
    }
}
