package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.content.res.ColorStateList
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.FrameLayout
import android.widget.TextView
import android.widget.Toast
import java.util.UUID

internal enum class NoticeKind(val wire: String, val message: Int) {
    COMPLETED("completed", R.string.agent_notice_completed),
    FAILED("failed", R.string.agent_notice_failed),
    ENDED("ended", R.string.agent_notice_ended),
    WAITING("waiting", R.string.agent_notice_waiting)
}

/** Something a session did that the user may want to know. */
internal data class AgentNotice(val kind: NoticeKind, val agent: String, val project: String, val session: Long)

internal sealed interface NoticesReply {
    /** The PC doesn't allow reading agents. */
    data object Off : NoticesReply

    /** The cursor is "host run:position" and asks for what follows. */
    data class Listed(val cursor: String, val notices: List<AgentNotice>, val skipped: Boolean) : NoticesReply
}

/** The cursor "new" only asks where the next notice will be. */
internal class AgentNoticesRequest(cursor: String, id: UUID = UUID.randomUUID()) :
    DevRequest<NoticesReply>("agent_notices", mapOf("cursor" to cursor), MAX_REPLY_BYTES, id) {

    override fun read(status: String, data: Map<String, Any?>?): NoticesReply? = when (status) {
        "off" -> if (data == null) NoticesReply.Off else null
        "ok" -> data?.let(::listed)
        else -> null
    }

    private fun listed(data: Map<String, Any?>): NoticesReply.Listed? {
        if (data.keys != setOf("cursor", "notices", "skipped")) return null
        val cursor = (data["cursor"] as? String)?.takeIf(CURSOR::matches) ?: return null
        val items = data["notices"] as? List<*> ?: return null
        if (items.size > MAX_NOTICES) return null
        return NoticesReply.Listed(cursor, items.map { notice(it) ?: return null },
            data["skipped"] as? Boolean ?: return null)
    }

    private fun notice(value: Any?): AgentNotice? {
        val map = value as? Map<*, *> ?: return null
        if (map.keys != setOf("kind", "agent", "project", "session")) return null
        return AgentNotice(
            NoticeKind.entries.find { it.wire == map["kind"] } ?: return null,
            (map["agent"] as? String)?.takeIf(::validProjectName) ?: return null,
            (map["project"] as? String)?.takeIf(::validProjectName) ?: return null,
            (map["session"] as? Long)?.takeIf { it > 0 } ?: return null
        )
    }

    companion object {
        const val MAX_REPLY_BYTES = 4096
        private const val MAX_NOTICES = 32
        private val CURSOR = Regex("[0-9a-f]{8}:(0|[1-9][0-9]{0,17})")
    }
}

/**
 * What survives a lost connection and a recreated screen, in memory only: where the next question starts and the
 * notices that the user did not act on, the latest one last. A session has at most one.
 */
internal class NoticeMemory {
    var cursor = "new"
        private set
    val pending = LinkedHashMap<Long, AgentNotice>()

    /** The open session is on the screen, so it needs no notice. */
    fun take(reply: NoticesReply.Listed, openSession: Long?) {
        // A restarted Host numbers its sessions again, so an earlier notice would lead to another one.
        if (cursor != "new" && cursor.substringBefore(':') != reply.cursor.substringBefore(':')) pending.clear()
        cursor = reply.cursor
        for (notice in reply.notices) {
            pending.remove(notice.session)
            if (notice.session != openSession) pending[notice.session] = notice
        }
    }
}

/**
 * Main-thread owner of the banner and of the questions for new notices. The banner lies over the header of every
 * screen, so no button of the deck moves under a finger. It stays until the user opens the session or dismisses it.
 * It waits for the first answer of the PC, so that it never covers the Connect button.
 */
internal class AgentNotices(
    activity: Activity,
    private val menu: DevMenu,
    private val memory: NoticeMemory = shared
) {
    private val context = activity
    private val handler = Handler(Looper.getMainLooper())
    private val banner: View = activity.layoutInflater.inflate(
        R.layout.agent_notice, activity.findViewById<ViewGroup>(android.R.id.content), false)
    private val text = banner.findViewById<TextView>(R.id.agent_notice_text)
    private var queue: DevQueue? = null
    private var asked: DevCall<NoticesReply>? = null
    // A Host from before the notices closes the connection on the question. These two stop a loop of that.
    private var answered = false
    private var unanswered = 0
    // From the first answer until the user disconnects, also while a lost connection is tried again.
    private var live = false
    private val again = Runnable { ask() }

    /** Called when the notices change. */
    var onChange: () -> Unit = {}

    init {
        activity.addContentView(banner, FrameLayout.LayoutParams(
            FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.TOP))
        // Stay below the system bar when the app is not in full screen.
        activity.findViewById<View>(R.id.plate).addOnLayoutChangeListener { panel, _, _, _, _, _, _, _, _ ->
            banner.translationY = panel.paddingTop.toFloat()
            // The places at the side of a wide screen stay free.
            val side = panel.findViewById<View>(R.id.header).let { header -> IntArray(2).also(header::getLocationInWindow)[0] }
            val room = banner.layoutParams as FrameLayout.LayoutParams
            if (room.leftMargin != side) {
                room.leftMargin = side
                banner.post { banner.requestLayout() }
            }
        }
        banner.setOnClickListener { open() }
        banner.findViewById<Button>(R.id.agent_notice_close).setOnClickListener {
            memory.pending.clear()
            render()
        }
        menu.onSessionSeen = { session ->
            memory.pending.remove(session)
            render()
        }
        render()
    }

    fun attach(queue: DevQueue) {
        handler.removeCallbacks(again)
        this.queue = queue
        asked = null
        ask()
    }

    /** The connection was lost. Pending notices stay. */
    fun detach() {
        handler.removeCallbacks(again)
        if (asked != null && !answered) unanswered++
        asked = null
        queue = null
    }

    /** The user disconnected, so the next connection may be to another Host. */
    fun release() {
        detach()
        answered = false
        unanswered = 0
        live = false
        render()
    }

    fun applyTheme() {
        val waiting = memory.pending.values.lastOrNull()?.kind == NoticeKind.WAITING
        val tone = if (waiting) Tone.HEAT else Tone.LIVE
        banner.background = GlassTouch(context, Material.SHELL, tone) { w, h, dp ->
            Shard.of(floatArrayOf(0f, 0f, w, 0f, w, h - 14 * dp, w * .3f, h, 0f, h - 4 * dp), 5 * dp)
        }
        text.setTextColor(context.role(R.color.ink))
        text.compoundDrawableTintList = ColorStateList.valueOf(context.role(tone.role))
        banner.findViewById<ShardButton>(R.id.agent_notice_close).applyTheme()
    }

    private fun ask() {
        val target = queue ?: return
        if (unanswered >= MAX_UNANSWERED) return
        lateinit var call: DevCall<NoticesReply>
        call = DevCall(AgentNoticesRequest(memory.cursor)) { outcome ->
            // A reply that was posted before a disconnect is no longer expected.
            if (asked === call) receive(outcome)
        }
        if (target.submit(call)) asked = call else handler.postDelayed(again, ASK_MILLIS)
    }

    private fun receive(outcome: DevOutcome<NoticesReply>) {
        asked = null
        answered = true
        unanswered = 0
        live = true
        val reply = (outcome as? DevOutcome.Reply)?.value
        if (reply is NoticesReply.Listed) memory.take(reply, menu.openSession)
        render()
        handler.postDelayed(again, if (reply is NoticesReply.Listed) ASK_MILLIS else OFF_MILLIS)
    }

    /** The notices on the screen, the latest one last. */
    val pending get() = if (live) memory.pending.values.toList() else emptyList()

    private fun open() = memory.pending.values.lastOrNull()?.let(::open)

    /** The notice goes once the screen of its session opens, so a refused project switch keeps it. */
    fun open(notice: AgentNotice) {
        if (menu.connected) return openAgentSession(menu, notice.project, notice.agent, notice.session)
        // Each new connection attempt closes the dialogs of the menu, so a dialog would go before it is read.
        Look.toast(context, context.getString(R.string.agent_notice_offline), Toast.LENGTH_LONG)
    }

    private fun render() {
        val latest = memory.pending.values.lastOrNull().takeIf { live }
        banner.visibility = if (latest == null) View.GONE else View.VISIBLE
        onChange()
        if (latest == null) return
        applyTheme()
        val line = context.getString(latest.kind.message, latest.agent, latest.project)
        val count = memory.pending.size
        val message = if (count == 1) line else context.getString(R.string.agent_notice_count, line, count)
        if (text.text.toString() != message) text.text = message
    }

    companion object {
        const val ASK_MILLIS = 3_000L
        const val OFF_MILLIS = 30_000L
        private const val MAX_UNANSWERED = 2

        private val shared = NoticeMemory()
    }
}
