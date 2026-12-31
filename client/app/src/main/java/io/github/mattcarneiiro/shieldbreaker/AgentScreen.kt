package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout

/** A title above a group of pieces. */
private fun section(context: Context, title: Int) = LinearLayout(context).apply {
    orientation = LinearLayout.VERTICAL
    setPadding(dp(6), dp(16), dp(6), dp(8))
    addView(Look.text(context, R.color.ink, 17f, facet = true).apply {
        setText(title)
        if (android.os.Build.VERSION.SDK_INT >= 28) isAccessibilityHeading = true
    })
}

private fun shard(context: Context, icon: Int, label: CharSequence, energy: Float = .5f) = ShardButton(context).apply {
    form = ShardButton.Form.KEY
    this.icon = icon
    text = label
    glass.energy = energy
}

/** The sessions of every project, read when the screen opens and after a dialog closes. */
internal class AgentScreen(private val container: ViewGroup, private val menu: DevMenu, onConnect: () -> Unit) {
    private val context = container.context
    private val connect = shard(context, R.drawable.glyph_link, context.getString(R.string.connect), .8f)
    private val actions = ShardGrid(context)
    private val list = LinearLayout(context).apply { orientation = LinearLayout.VERTICAL }
    private val note = Look.text(context, R.color.ink_soft, 15f).apply { setPadding(dp(6), dp(4), dp(6), dp(10)) }
    private var asked = false
    private val refresh = shard(context, R.drawable.glyph_refresh, context.getString(R.string.agents_refresh))

    init {
        val start = shard(context, R.drawable.glyph_agent, context.getString(R.string.agents_start), .7f)
        start.detail = context.getString(R.string.agents_start_hint)
        menu.bind(start, menu.tool(R.string.agent_menu))
        // An agent works on a project, so without one the choice comes first.
        start.setOnClickListener {
            val projects = menu.projects as? ProjectPicker
            if (projects != null && projects.current == null) projects.choose() else menu.open(menu.tool(R.string.agent_menu))
        }
        refresh.setOnClickListener { load() }
        actions.apply {
            columns = 2
            weights = floatArrayOf(.62f, .38f)
            addView(start)
            addView(refresh)
        }
        container.addView(actions)
        container.addView(section(context, R.string.agent_sessions_menu))
        container.addView(note)
        container.addView(connect, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        connect.setOnClickListener { onConnect() }
        container.addView(list)
        connection()
    }

    fun connection() {
        refresh.isEnabled = menu.connected
        actions.visibility = if (menu.connected) View.VISIBLE else View.GONE
        connect.visibility = if (menu.connected) View.GONE else View.VISIBLE
        if (!menu.connected) {
            asked = false
            list.removeAllViews()
            note.setText(R.string.agents_offline)
            note.visibility = View.VISIBLE
        } else if (container.isShown) load()
    }

    fun load() {
        if (!menu.connected) return
        refresh.waiting(true)
        val sent = menu.submit(AgentSessionsRequest(), {
            refresh.waiting(false)
            list.removeAllViews()
            note.setText(R.string.dev_blocked)
            note.visibility = View.VISIBLE
        }) { reply ->
            refresh.waiting(false)
            show(reply)
        }
        if (!sent) refresh.waiting(false)
        else if (!asked) {
            asked = true
            note.setText(R.string.agent_session_loading)
        }
    }

    private fun show(reply: AgentSessionList) {
        list.removeAllViews()
        note.visibility = if (reply.sessions.isEmpty() || reply.truncated) View.VISIBLE else View.GONE
        note.setText(if (reply.truncated) R.string.agents_partial else R.string.agent_sessions_empty)
        for (entry in reply.sessions) {
            val lines = AgentSessionsTool.describe(menu, entry).split('\n', limit = 2)
            val waiting = entry.session.state == AgentRunState.WAITING
            list.addView(shard(context, if (waiting) R.drawable.glyph_warn else R.drawable.glyph_chat, lines[0], .4f).apply {
                detail = lines.getOrNull(1)
                tone = if (waiting) Tone.HEAT else Tone.LIVE
                setOnClickListener { AgentSessionsTool.showActions(menu, entry) }
            }, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT)
                .apply { bottomMargin = container.dp(1) })
        }
    }
}
