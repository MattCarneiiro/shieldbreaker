package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.graphics.Typeface
import android.os.Handler
import android.os.Looper
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import java.util.UUID

/** One part of the latest run's output. The cursor asks for the next part and is opaque apart from its run. */
internal data class LogPart(val project: String, val run: LastRun, val cursor: String, val text: String,
                            val skipped: Boolean, val more: Boolean) {
    val runId get() = cursor.substringBefore(':')
}

internal sealed interface LogReply {
    data object NoProject : LogReply
    data object NoRun : LogReply
    data class Part(val value: LogPart) : LogReply
}

internal class LogReadRequest(cursor: String, id: UUID = UUID.randomUUID()) :
    DevRequest<LogReply>("logs_read", mapOf("cursor" to cursor), MAX_REPLY_BYTES, id) {

    override fun read(status: String, data: Map<String, Any?>?): LogReply? = when (status) {
        "no_project" -> if (data == null) LogReply.NoProject else null
        "no_run" -> if (data == null) LogReply.NoRun else null
        "ok" -> data?.let(::part)?.let(LogReply::Part)
        else -> null
    }

    private fun part(data: Map<String, Any?>): LogPart? {
        if (data.keys != setOf("project", "run", "cursor", "text", "skipped", "more")) return null
        val text = data["text"] as? String ?: return null
        if (text.any { it.isISOControl() && it != '\n' && it != '\t' }) return null
        return LogPart(
            (data["project"] as? String)?.takeIf(::validProjectName) ?: return null,
            readRun(data["run"]) ?: return null,
            (data["cursor"] as? String)?.takeIf(CURSOR::matches) ?: return null,
            text,
            data["skipped"] as? Boolean ?: return null,
            data["more"] as? Boolean ?: return null
        )
    }

    companion object {
        const val MAX_REPLY_BYTES = 8 * 1024

        /** No run has the number 0, so the Host starts near the end of the latest one. */
        const val START = "0:0"
        private val CURSOR = Regex("(0|[1-9][0-9]{0,17}):(0|[1-9][0-9]{0,17})")
    }
}

/** Developer menu entry that follows the output of the latest run in the selected project. */
internal object LogTool : DevTool {
    override val label = R.string.log_title

    override fun open(menu: DevMenu) {
        menu.submit(LogReadRequest(LogReadRequest.START)) { reply ->
            when (reply) {
                is LogReply.Part -> LogDialog(menu).show(reply.value)
                LogReply.NoProject -> tell(menu, R.string.task_no_project)
                LogReply.NoRun -> tell(menu, R.string.log_none)
            }
        }
    }

    private fun tell(menu: DevMenu, message: Int) {
        menu.show(AlertDialog.Builder(menu.context).setTitle(R.string.log_title).setMessage(message)
            .setPositiveButton(android.R.string.ok, null))
    }
}

/** While it is on screen it asks for new output every second, until the run has ended and nothing is left. */
private class LogDialog(private val menu: DevMenu) {
    private val builder = AlertDialog.Builder(menu.context)
    private val context = builder.context
    private val status = TextView(context).apply {
        setTextAppearance(android.R.style.TextAppearance_Material_Subhead)
        setPadding(0, 0, 0, dp(8))
    }
    private val output = TextView(context).apply {
        typeface = Typeface.MONOSPACE
        textSize = 13f
    }
    private val scroll = ScrollView(context).apply { addView(output) }
    private var follow = true
    private val handler = Handler(Looper.getMainLooper())
    private val shown = StringBuilder()
    private lateinit var dialog: AlertDialog
    private lateinit var last: LogPart
    private val tick = Runnable { if (dialog.isShowing) read() }

    init {
        // The new height is only known after the layout.
        output.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ ->
            if (follow) scroll.scrollTo(0, output.height)
        }
    }

    fun show(first: LogPart) {
        update(first)
        dialog = menu.show(builder
            .setTitle(context.getString(R.string.task_status_title, first.run.name, first.project))
            .setView(LinearLayout(context).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(dp(24), dp(8), dp(24), dp(8))
                // Take all the height that the dialog can get, so that nothing moves while lines arrive.
                minimumHeight = context.resources.displayMetrics.heightPixels
                addView(status)
                addView(scroll, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
            })
            .setPositiveButton(R.string.log_close, null))
        // Closing, a lost connection and a stopped Activity all dismiss the dialog.
        dialog.setOnDismissListener { handler.removeCallbacks(tick) }
        schedule()
    }

    private fun read() {
        val sent = menu.submit(LogReadRequest(last.cursor)) { reply ->
            if (dialog.isShowing) {
                // The project selection or the run is gone, so the text stays and the updates end.
                if (reply is LogReply.Part) {
                    update(reply.value)
                    schedule()
                }
            }
        }
        // Another request is waiting. Try again later.
        if (!sent) schedule()
    }

    private fun schedule() {
        handler.removeCallbacks(tick)
        if (last.more) handler.post(tick)
        else if (last.run.state == RunState.RUNNING) handler.postDelayed(tick, REFRESH_MILLIS)
    }

    private fun update(part: LogPart) {
        if (::last.isInitialized && last.runId != part.runId) {
            shown.clear()
            dialog.setTitle(context.getString(R.string.task_status_title, part.run.name, part.project))
        }
        last = part
        val state = part.run.describe(context)
        if (status.text.toString() != state) status.text = state
        if (part.skipped) {
            if (shown.isNotEmpty() && !shown.endsWith('\n')) shown.append('\n')
            shown.append(context.getString(R.string.log_skipped)).append('\n')
        }
        shown.append(part.text)
        if (shown.length > MAX_CHARS) {
            // Drop whole lines when possible, so the first visible line stays readable.
            val cut = shown.length - MAX_CHARS
            val line = shown.indexOf("\n", cut)
            shown.delete(0, if (line in cut until cut + 1_000) line + 1 else cut)
        }
        val text = if (shown.isEmpty()) context.getString(R.string.log_empty) else shown.toString().trimEnd('\n')
        if (output.text.toString() == text) return
        // Follow new output only while the reader is at the end.
        follow = scroll.scrollY + scroll.height >= output.height - dp(24)
        output.text = text
    }

    private fun dp(value: Int) = (value * context.resources.displayMetrics.density).toInt()

    private companion object {
        const val REFRESH_MILLIS = 1_000L
        const val MAX_CHARS = 24_000
    }
}
