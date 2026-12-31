package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Handler
import android.os.Looper
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import java.util.UUID

internal enum class ServerState(val wire: String) { UP("up"), DOWN("down"), UNHEALTHY("unhealthy") }

internal data class ServerInfo(val name: String, val state: ServerState, val latencyMs: Long?)

/** A null list means the Host could not check. */
internal data class ServersReply(val servers: List<ServerInfo>?)

internal class ServersStatusRequest(id: UUID = UUID.randomUUID()) :
    DevRequest<ServersReply>("servers_status", maxReplyBytes = MAX_REPLY_BYTES, id = id) {

    override fun read(status: String, data: Map<String, Any?>?): ServersReply? = when (status) {
        "ok" -> data?.takeIf { it.keys == setOf("servers") }?.let { readServers(it["servers"]) }?.let(::ServersReply)
        "failed" -> if (data == null) ServersReply(null) else null
        else -> null
    }

    private fun readServers(value: Any?): List<ServerInfo>? {
        val entries = value as? List<*> ?: return null
        if (entries.size > MAX_SERVERS) return null
        val names = mutableSetOf<String>()
        return entries.map { entry ->
            val fields = entry as? Map<*, *> ?: return null
            if (fields.keys != setOf("name", "state", "latencyMs")) return null
            val name = fields["name"] as? String ?: return null
            // Server names follow the workspace name rules.
            if (!validProjectName(name) || !names.add(name)) return null
            val state = ServerState.entries.find { it.wire == fields["state"] } ?: return null
            val latency = fields["latencyMs"]
            if (state == ServerState.DOWN) {
                if (latency != null) return null
                ServerInfo(name, state, null)
            } else {
                ServerInfo(name, state, (latency as? Long)?.takeIf { it in 0..Int.MAX_VALUE } ?: return null)
            }
        }
    }

    companion object {
        const val MAX_REPLY_BYTES = 2 * 1024
        private const val MAX_SERVERS = 8
    }
}

/** Developer menu entry for the servers that the PC owner registered. */
internal object ServerTool : DevTool {
    override val label = R.string.servers_title

    override fun open(menu: DevMenu) {
        menu.submit(ServersStatusRequest()) { ServerDialog(menu).show(it) }
    }
}

/** While it is on screen it asks again every five seconds and updates its rows in place. */
private class ServerDialog(private val menu: DevMenu) {
    private val builder = GlassDialog(menu.context)
    private val context = builder.context
    private val rows = LinearLayout(context).apply {
        orientation = LinearLayout.VERTICAL
        setPadding(dp(24), dp(8), dp(24), dp(8))
    }
    private val handler = Handler(Looper.getMainLooper())
    private lateinit var dialog: AlertDialog
    private val tick = Runnable { if (dialog.isShowing) refresh() }

    fun show(reply: ServersReply) {
        update(reply)
        dialog = menu.show(builder.setTitle(R.string.servers_title)
            .setView(ScrollView(context).apply { addView(rows) })
            .setNeutralButton(R.string.servers_refresh, null)
            .setPositiveButton(R.string.servers_close, null))
        // Closing, a lost connection and a stopped Activity all dismiss the dialog.
        dialog.setOnDismissListener { handler.removeCallbacks(tick) }
        // A listener set on the shown button keeps the dialog open.
        dialog.getButton(AlertDialog.BUTTON_NEUTRAL).setOnClickListener { refresh() }
        schedule()
    }

    /** Skips the request while another one is waiting, and restarts the five-second wait either way. */
    private fun refresh() {
        menu.submit(ServersStatusRequest()) { if (dialog.isShowing) update(it) }
        schedule()
    }

    private fun schedule() {
        handler.removeCallbacks(tick)
        handler.postDelayed(tick, REFRESH_MILLIS)
    }

    private fun update(reply: ServersReply) {
        val servers = reply.servers
        val lines = when {
            servers == null -> listOf(context.getString(R.string.servers_failed))
            servers.isEmpty() -> listOf(context.getString(R.string.servers_empty))
            else -> servers.map(::describe)
        }
        // Keep the existing views, so the dialog doesn't flicker, jump or lose focus.
        while (rows.childCount > lines.size) rows.removeViewAt(rows.childCount - 1)
        lines.forEachIndexed { index, line ->
            val row = rows.getChildAt(index) as TextView? ?: newRow().also(rows::addView)
            if (row.text.toString() != line) row.text = twoTone(context, line)
        }
    }

    /** The state is written out, so it never depends on color. */
    private fun describe(server: ServerInfo): String = server.name + "\n" + when (server.state) {
        ServerState.UP -> context.getString(R.string.server_up, server.latencyMs)
        ServerState.UNHEALTHY -> context.getString(R.string.server_unhealthy, server.latencyMs)
        ServerState.DOWN -> context.getString(R.string.server_down)
    }

    private fun newRow() = TextView(context).apply {
        Look.heading(this)
        background = GlassDrawable(context, Material.SUNKEN)
        setPadding(dp(18), dp(12), dp(18), dp(12))
        layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT,
            LinearLayout.LayoutParams.WRAP_CONTENT).apply { bottomMargin = dp(3) }
    }

    private fun dp(value: Int) = (value * context.resources.displayMetrics.density).toInt()

    private companion object {
        const val REFRESH_MILLIS = 5_000L
    }
}
