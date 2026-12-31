package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout

/** A title with an optional line about it, above a group of pieces. */
internal fun section(context: Context, title: Int, hint: Int = 0) = LinearLayout(context).apply {
    orientation = LinearLayout.VERTICAL
    setPadding(dp(6), dp(16), dp(6), dp(8))
    addView(Look.text(context, R.color.ink, 17f, facet = true).apply {
        setText(title)
        if (android.os.Build.VERSION.SDK_INT >= 28) isAccessibilityHeading = true
    })
    if (hint != 0) addView(Look.text(context, R.color.ink_soft, 14f).apply { setText(hint) })
}

private fun shard(context: Context, form: ShardButton.Form, icon: Int, label: CharSequence, energy: Float = .5f) =
    ShardButton(context).apply {
        this.form = form
        this.icon = icon
        text = label
        glass.energy = energy
    }

/** A group of slots shows the filled ones. With none, its line says where to fill one. */
private class SlotGroup(private val group: ActionGroup, private val heading: ViewGroup, private val grid: ShardGrid) {
    fun show(slots: PcSlots) {
        val where = whereToFill(group) ?: return
        var none = true
        for (i in 0 until grid.childCount) {
            val tile = grid.getChildAt(i)
            val missing = slots.missing(tile.tag as RemoteAction)
            tile.visibility = if (missing) View.GONE else View.VISIBLE
            none = none && missing
        }
        grid.visibility = if (none) View.GONE else View.VISIBLE
        (heading.getChildAt(1) as android.widget.TextView).setText(if (none) where else group.hint)
    }
}

/** Everything the PC accepts from the tablet, without a page to set up first. */
internal class ControlScreen(private val container: ViewGroup, private val remote: RemotePanel, wide: Boolean) {
    private val tiles = mutableListOf<Pair<ShardButton, RemoteAction>>()
    private val groups = mutableListOf<SlotGroup>()

    init {
        val context = container.context
        for ((group, actions) in ActionLook.catalogue) {
            if (group == ActionGroup.MEDIA) continue
            val heading = section(context, group.title, group.hint)
            container.addView(heading)
            // Five pieces make a row of three and a row of two wider ones.
            val grid = ShardGrid(context).apply {
                columns = if (actions.size == 5) 3 else 4
                fills = actions.size == 5
            }
            groups += SlotGroup(group, heading, grid)
            for (action in actions) {
                val look = ActionLook.of(action)
                val tile = shard(context, if (wide) ShardButton.Form.PIECE else ShardButton.Form.TILE, look.icon,
                    context.getString(look.label))
                tile.tag = action
                tiles += tile to action
                grid.addView(tile)
            }
            container.addView(grid)
        }
        remote.bindFixed(tiles)
    }

    /**
     * The name that the user gave a button for a slot comes first, then the name of the PC.
     */
    fun name(pages: DeckPages, slots: PcSlots) {
        val buttons = pages.pages.flatMap(pages::buttonsOn)
        for ((tile, action) in tiles) {
            val look = ActionLook.of(action)
            val label = tile.context.getString(look.label)
            val own = if (look.group == ActionGroup.APPS || look.group == ActionGroup.PC) null
                else buttons.firstOrNull { it.action == action && !isDefaultName(it.name, label) }?.name
            val name = (own ?: slots.name(action))?.takeIf { !it.equals(label, ignoreCase = true) }
            tile.text = name ?: label
            tile.detail = if (name == null) null else label
        }
        groups.forEach { it.show(slots) }
        remote.bindFixed(tiles)
    }
}

/** The catalogue. One tap puts something on the chosen page. A second tap on the same piece opens its editor. */
internal class AddScreen(
    private val container: ViewGroup,
    wide: Boolean,
    private val onAction: (RemoteAction) -> Unit,
    private val onWidget: (DeckWidget) -> Unit
) {
    private val actions = mutableMapOf<RemoteAction, ShardButton>()
    private val widgets = mutableMapOf<DeckWidget, ShardButton>()
    private val groups = mutableListOf<SlotGroup>()

    init {
        val context = container.context
        for ((group, entries) in ActionLook.catalogue) {
            val heading = section(context, group.title, group.hint)
            container.addView(heading)
            val grid = ShardGrid(context).apply { columns = if (!wide) 2 else if (entries.size == 6) 3 else 4 }
            groups += SlotGroup(group, heading, grid)
            for (action in entries) {
                val look = ActionLook.of(action)
                val tile = shard(context, ShardButton.Form.KEY, look.icon, context.getString(look.label), .4f)
                tile.tag = action
                tile.setOnClickListener { onAction(action) }
                actions[action] = tile
                grid.addView(tile)
            }
            container.addView(grid)
        }
        container.addView(section(context, R.string.group_live, R.string.group_live_hint))
        val grid = ShardGrid(context).apply { columns = if (wide) 3 else 2 }
        for (widget in DeckWidget.entries) {
            val tile = shard(context, ShardButton.Form.KEY, WidgetPanel.icon(widget),
                context.getString(WidgetPanel.title(widget)), .4f)
            tile.tag = widget
            tile.setOnClickListener { onWidget(widget) }
            widgets[widget] = tile
            grid.addView(tile)
        }
        container.addView(grid)
    }

    fun mark(pages: DeckPages, slots: PcSlots) {
        for ((action, tile) in actions.filterKeys { it.isSlot }) {
            val label = tile.context.getString(ActionLook.of(action).label)
            val name = slots.name(action)?.takeIf { !it.equals(label, ignoreCase = true) }
            tile.text = name ?: label
            tile.detail = if (name == null) null else label
        }
        groups.forEach { it.show(slots) }
        val used = pages.buttons.map { it.action }.toSet()
        for ((action, tile) in actions) show(tile, action in used, R.string.add_edit)
        for ((widget, tile) in widgets) show(tile, widget in pages.widgets, R.string.add_there)
    }

    private fun show(tile: ShardButton, there: Boolean, state: Int) {
        tile.chosen = there
        tile.mark = if (there) ShardButton.Mark.CHECK else ShardButton.Mark.PLUS
        tile.contentDescription = tile.context.getString(R.string.tile_accessibility, tile.text,
            tile.context.getString(if (there) state else R.string.add_this))
    }
}

/** The selected project: its name, what Git says and what can be done with it. Used on two screens. */
internal class ProjectPanel(private val panel: ShardPanel, private val projects: ProjectPicker, menu: DevMenu,
                            private val chooses: Boolean, private val onConnect: () -> Unit) {
    private val context = panel.context
    private val name = Look.text(context, R.color.ink, 19f, facet = true).apply {
        maxLines = 1
        ellipsize = android.text.TextUtils.TruncateAt.END
    }
    private val state = Look.text(context, R.color.ink_soft, 14f).apply { maxLines = 2 }
    private val pick = shard(context, ShardButton.Form.PIECE, R.drawable.glyph_folder, context.getString(R.string.project_pick))
    private val git = shard(context, ShardButton.Form.PIECE, R.drawable.glyph_git, context.getString(R.string.project_git))
    private val test = shard(context, ShardButton.Form.PIECE, R.drawable.glyph_test, context.getString(R.string.project_test))
    private val code = shard(context, ShardButton.Form.PIECE, R.drawable.glyph_code, context.getString(R.string.project_code))
    private val grid = ShardGrid(context)
    private val across: Int
    private val list: View? = panel.findViewById(R.id.projects)

    init {
        list?.let(panel::removeView)
        panel.orientation = LinearLayout.VERTICAL
        panel.setPadding(panel.dp(16), panel.dp(14), panel.dp(16), panel.dp(8))
        val texts = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(6), 0, dp(6), dp(10))
            addView(name)
            addView(state)
        }
        panel.addView(texts)
        panel.addView(grid, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        val beside = panel.parent is ShardGrid
        for (key in listOf(pick, git, test, code)) if (beside) key.form = ShardButton.Form.KEY
        across = if (beside) 2 else 4
        pick.setOnClickListener { if (projects.connected) projects.choose() else onConnect() }
        git.setOnClickListener { projects.showGitStatus() }
        // The Projects screen has a piece for each tool below, so its panel keeps to the project itself.
        listOfNotNull(pick, git, list).forEach(grid::addView)
        if (!chooses) git.form = ShardButton.Form.KEY
        menu.bind(test, menu.tool(R.string.test_menu))
        menu.bind(code, menu.tool(R.string.vscode_open))
        if (chooses) listOf(test, code).forEach(grid::addView)
        update()
    }

    fun update() {
        val project = projects.current
        name.text = project ?: context.getString(R.string.project_none)
        val summary = projects.git
        state.text = when {
            !projects.connected -> context.getString(R.string.project_offline)
            project == null -> context.getString(R.string.project_none_hint)
            summary == null -> context.getString(R.string.project_selected_line)
            else -> {
                val changes = summary.staged + summary.modified + summary.untracked + summary.conflicts
                val branch = summary.branch ?: context.getString(R.string.git_detached)
                if (changes == 0) context.getString(R.string.project_clean, branch)
                else context.resources.getQuantityString(R.plurals.project_changes, changes, branch, changes)
            }
        }
        val open = projects.connected && project != null
        for (view in listOf(git, test, code)) view.visibility = if (open) View.VISIBLE else View.GONE
        list?.visibility = if (projects.connected) View.VISIBLE else View.GONE
        pick.visibility = if (chooses || !projects.connected) View.VISIBLE else View.GONE
        grid.columns = if (!open) 1 else if (chooses) across else 2
        pick.form = if (open && across == 4) ShardButton.Form.PIECE else ShardButton.Form.KEY
        pick.icon = if (projects.connected) R.drawable.glyph_folder else R.drawable.glyph_link
        pick.setText(when {
            !projects.connected -> R.string.connect
            open -> R.string.project_pick
            else -> R.string.projects_choose
        })
    }
}

/** What the agents need from the user now, and the way to them. */
internal class AgentPanel(private val panel: ShardPanel, private val notices: AgentNotices, private val menu: DevMenu,
                          private val onOpen: () -> Unit) {
    private val context = panel.context
    private val title = Look.text(context, R.color.ink, 19f, facet = true)
    private val state = Look.text(context, R.color.ink_soft, 14f).apply { maxLines = 3 }
    private val first = shard(context, ShardButton.Form.PIECE, R.drawable.glyph_agent, "")

    init {
        panel.orientation = LinearLayout.VERTICAL
        panel.setPadding(panel.dp(20), panel.dp(14), panel.dp(16), panel.dp(8))
        title.setText(R.string.place_agents)
        panel.addView(LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(6), 0, dp(6), dp(10))
            addView(title)
            addView(state)
        })
        // Side by side with the project, both buttons stay on one line.
        if (panel.parent is ShardGrid) panel.addView(View(context), LinearLayout.LayoutParams(0, 0, 1f))
        panel.addView(first, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        first.form = ShardButton.Form.KEY
        first.setOnClickListener { notices.pending.lastOrNull()?.let(notices::open) ?: onOpen() }
        update()
    }

    fun update() {
        val notice = notices.pending.lastOrNull()
        val waiting = notice?.kind == NoticeKind.WAITING
        state.text = when {
            notice != null -> context.getString(notice.kind.message, notice.agent, notice.project)
            menu.connected -> context.getString(R.string.agents_quiet)
            else -> context.getString(R.string.agents_offline)
        }
        first.tone = if (waiting) Tone.HEAT else Tone.LIVE
        first.icon = if (waiting) R.drawable.glyph_warn else R.drawable.glyph_agent
        first.setText(when {
            waiting -> R.string.agent_review_request
            notice != null -> R.string.agent_sessions_open
            else -> R.string.agents_open
        })
    }
}

/** The projects of the PC and the tools for the selected one. */
internal class ProjectScreen(container: ViewGroup, menu: DevMenu, wide: Boolean) {
    init {
        val context = container.context
        val all = container.findViewById<ShardButton>(R.id.dev_menu)
        container.removeView(all)
        fun tools(title: Int, across: Int, vararg entries: Pair<Int, Int>): ShardGrid {
            container.addView(section(context, title))
            val grid = ShardGrid(context).apply { columns = across }
            for ((label, icon) in entries) {
                val tile = shard(context, ShardButton.Form.TILE, icon, context.getString(label))
                menu.bind(tile, menu.tool(label))
                grid.addView(tile)
            }
            container.addView(grid)
            return grid
        }
        tools(R.string.group_project, if (wide) 6 else 3,
            R.string.vscode_open to R.drawable.glyph_code,
            R.string.test_menu to R.drawable.glyph_test,
            R.string.build_menu to R.drawable.glyph_build,
            R.string.task_menu to R.drawable.glyph_run,
            R.string.log_title to R.drawable.glyph_log,
            R.string.agent_menu to R.drawable.glyph_agent)
        tools(R.string.group_pc, 4,
            R.string.docker_containers to R.drawable.glyph_docker,
            R.string.servers_title to R.drawable.glyph_server,
            R.string.wsl to R.drawable.glyph_linux).addView(all)
    }
}

/** The sessions of every project, read when the screen opens and after a dialog closes. */
internal class AgentScreen(private val container: ViewGroup, private val menu: DevMenu, onConnect: () -> Unit) {
    private val context = container.context
    private val connect = shard(context, ShardButton.Form.KEY, R.drawable.glyph_link, context.getString(R.string.connect), .8f)
    private val actions = ShardGrid(context)
    private val list = LinearLayout(context).apply { orientation = LinearLayout.VERTICAL }
    private val note = Look.text(context, R.color.ink_soft, 15f).apply { setPadding(dp(6), dp(4), dp(6), dp(10)) }
    private var asked = false
    private val refresh = shard(context, ShardButton.Form.KEY, R.drawable.glyph_refresh, context.getString(R.string.agents_refresh))

    init {
        val start = shard(context, ShardButton.Form.KEY, R.drawable.glyph_agent, context.getString(R.string.agents_start), .7f)
        start.detail = context.getString(R.string.agents_start_hint)
        menu.bind(start, menu.tool(R.string.agent_menu))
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
            list.addView(shard(context, ShardButton.Form.KEY,
                if (waiting) R.drawable.glyph_warn else R.drawable.glyph_chat, lines[0], .4f).apply {
                detail = lines.getOrNull(1)
                tone = if (waiting) Tone.HEAT else Tone.LIVE
                setOnClickListener { AgentSessionsTool.showActions(menu, entry) }
            }, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT)
                .apply { bottomMargin = container.dp(1) })
        }
    }
}

/** The pages as tabs. The light under the selected one moves to the next. */
internal class PageTabs(private val row: LinearLayout, private val onSelect: (DeckPage) -> Unit) {
    fun show(pages: List<DeckPage>, selected: DeckPage) {
        // Keep the views while the pages stay the same, so that the tap that selected one can finish.
        if (pages.map { it.id to it.name } != row.tag) {
            row.tag = pages.map { it.id to it.name }
            row.removeAllViews()
            for (page in pages) row.addView(ShardButton(row.context).apply {
                form = ShardButton.Form.CHIP
                text = page.name
                tag = "page_${page.id}"
                setOnClickListener { onSelect(page) }
            }, LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, row.dp(52)))
        }
        for ((index, page) in pages.withIndex()) (row.getChildAt(index) as ShardButton).apply {
            chosen = page == selected
            glass.energy = if (chosen) .95f else .18f
            glass.redraw()
            if (chosen) post { (row.parent as View).let { it.scrollTo((left - it.width / 3).coerceAtLeast(0), 0) } }
        }
    }
}
