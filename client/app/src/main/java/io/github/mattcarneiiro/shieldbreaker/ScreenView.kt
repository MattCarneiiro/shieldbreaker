package io.github.mattcarneiiro.shieldbreaker

import android.annotation.SuppressLint
import android.content.Context
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.widget.HorizontalScrollView
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

/** What the screen needs from the rest of the app. */
internal interface ScreenHost {
    val paired: Boolean
    fun connect()
    fun pair()
    fun open(tool: ScreenTool)
    /** The line about a tool, such as the chosen project, and whether it waits for the user. */
    fun note(tool: ScreenTool): Pair<CharSequence?, Boolean>
    fun explainPc()
    /** The PC has allowed this again, so the parts that stopped at a refusal ask once more. */
    fun unblocked(permission: String)
    /** The pieces changed, so the parts that show them start or stop. */
    fun changed()
}

/**
 * The screen that the owner put together on the PC: its pages as tabs, when there are several, and the pieces of one of
 * them, which fill the room. Nothing on it can be edited here.
 */
internal class ScreenView(
    private val container: LinearLayout,
    private val remote: RemotePanel,
    private val volume: VolumeControl,
    private val slots: PcSlots,
    private val store: ScreenStore,
    private val host: ScreenHost,
    private val now: () -> Long = System::currentTimeMillis
) : PcPart {
    private val context = container.context
    internal var layout = store.load()
        private set

    /** The page that the user sees, by name, so that it stays when the screen changes. */
    internal var page: String? = null
        private set
    private var pageIndex = 0

    /** The page of the program in front on the PC, as far as the tablet has heard of it. */
    internal var profile: String? = null
        private set

    private var requests: SmallRequests? = null
    private val sync = ScreenSync({ layout.version }, ::receive)
    private val handler = Handler(Looper.getMainLooper())

    // Permissions that the PC allowed after the last screen arrived.
    private val allowed = mutableSetOf<String>()
    private var opening: String? = null

    private class Shown(val piece: ScreenPiece, val kind: PieceKind, val view: View, val name: CharSequence)

    private var shown = emptyList<Shown>()
    private var built: List<Any?>? = null
    private var status = LiveStatus(context.getString(R.string.disconnected), R.color.ink_soft)
    private var pc: PcState = PcState.Offline

    // A new screen waits until the finger is up, so that no piece moves away from under it.
    private var touching = false
    private var waiting: ScreenLayout? = null

    private val tabs = LinearLayout(context)
    private val row = HorizontalScrollView(context).apply {
        isHorizontalScrollBarEnabled = false
        isHorizontalFadingEdgeEnabled = true
        setFadingEdgeLength(dp(20))
        addView(tabs)
    }
    private val board = Board(context)
    private val empty = Empty(context)

    private val clock = object : Runnable {
        override fun run() {
            shown.forEach { (it.view as? ReadoutTile)?.show(now()) }
            tick()
        }
    }
    private var running = false

    init {
        container.addView(row, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        container.addView(board, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
        container.addView(empty, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
    }

    private val online get() = requests != null

    /** Builds the screen that the tablet has. Called once, when the rest of the app is there. */
    fun draw() = render()

    /** Called by the container for every touch on the screen. */
    fun touched(event: MotionEvent) {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> touching = true
            // The tap of this finger is delivered first.
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> handler.post {
                touching = false
                waiting?.let {
                    waiting = null
                    replace(it)
                }
            }
        }
    }

    override fun attach(requests: SmallRequests) {
        this.requests = requests
        sync.attach(requests)
        update()
    }

    override fun detach() {
        requests = null
        sync.detach()
        waiting = null
        allowed.clear()
        opening?.let {
            remote.caution(context.getString(R.string.programs_unsure, it), context.getString(R.string.programs_unsure_hint))
        }
        opening = null
        update()
    }

    private fun receive(next: ScreenLayout) {
        store.save(next)
        if (touching) waiting = next else replace(next)
    }

    private fun replace(next: ScreenLayout) {
        val before = blockedIds()
        layout = next
        allowed.clear()
        render()
        val still = blockedIds()
        for (entry in shown) if (entry.piece.id in before && entry.piece.id !in still)
            entry.kind.permissions.forEach(host::unblocked)
    }

    /** The pairing was removed, and the screen belonged to that PC. */
    fun forget() {
        store.clear()
        waiting = null
        page = null
        profile = null
        replace(ScreenLayout())
    }

    fun restore(page: String?, profile: String?) {
        this.page = page
        this.profile = profile
        pageIndex = layout.pages.indexOfFirst { it.name == page }.coerceAtLeast(0)
        render()
    }

    /**
     * A rule of the PC matches the program in front. A page chosen by hand stays until the PC names another one.
     */
    fun follow(name: String?) {
        if (name == null || name.equals(profile, ignoreCase = true)) return
        profile = name
        layout.pages.firstOrNull { it.name.equals(name, ignoreCase = true) }?.let(::select)
    }

    private fun select(next: ScreenPage) {
        if (next.name == page) return
        page = next.name
        pageIndex = layout.pages.indexOf(next)
        render()
    }

    /** The view of a piece that is on the screen, or null. */
    fun view(id: String): View? = shown.firstOrNull { it.piece.id == id }?.view

    fun has(piece: LivePiece) = shown.any { (it.kind as? PieceKind.Live)?.piece == piece }

    fun has(tool: ScreenTool) = shown.any { (it.kind as? PieceKind.Tool)?.tool == tool }

    fun status(next: LiveStatus) {
        status = next
        shown.forEach { (it.view as? ReadoutTile)?.show(next) }
    }

    fun load(next: PcState) {
        pc = next
        shown.forEach { (it.view as? PcTile)?.show(next) }
    }

    fun start() {
        running = true
        clock.run()
    }

    fun stop() {
        running = false
        handler.removeCallbacks(clock)
    }

    // Wake just after each minute boundary instead of polling every second.
    private fun tick() {
        handler.removeCallbacks(clock)
        if (running && has(LivePiece.CLOCK)) handler.postDelayed(clock, MINUTE - now() % MINUTE + 50)
    }

    private fun current(): ScreenPage? {
        val pages = layout.pages
        return pages.firstOrNull { it.name == page } ?: pages.getOrNull(pageIndex.coerceAtMost(pages.lastIndex))
    }

    private fun render() {
        val current = current()
        page = current?.name ?: page
        current?.let { pageIndex = layout.pages.indexOf(it) }
        val pieces = current?.pieces.orEmpty().distinctBy { it.id }
            .mapNotNull { piece -> ScreenPieces.of(piece.id)?.let { piece to it } }
        renderTabs(current)
        board.visibility = if (pieces.isEmpty()) View.GONE else View.VISIBLE
        empty.visibility = if (pieces.isEmpty()) View.VISIBLE else View.GONE
        val key = listOf(current?.name) + pieces.map { it.first.id to it.first.name }
        if (key != built) {
            built = key
            val focus = shown.firstOrNull { it.view.hasFocus() }?.piece?.id
            board.grid.removeAllViews()
            shown = pieces.map { (piece, kind) -> make(piece, kind) }
            shown.forEach { board.grid.addView(it.view) }
            board.needs = shown.map { need(it.kind) }
            board.scrollTo(0, 0)
            shown.firstOrNull { it.piece.id == focus }?.view?.requestFocus()
            volume.show(shown.mapNotNull { (it.view as? VolumeTile)?.level })
        } else {
            val latest = pieces.associate { it.first.id to it.first }
            shown = shown.map { Shown(latest.getValue(it.piece.id), it.kind, it.view, it.name) }
        }
        val locked = blockedIds()
        remote.screenBlocked = shown.filter { it.piece.id in locked }
            .mapNotNull { (it.kind as? PieceKind.Action)?.action }.toSet()
        remote.nameOf = shown.mapNotNull { entry ->
            (entry.kind as? PieceKind.Action)?.let { it.action to entry.name }
        }.toMap()
        remote.bind(shown.mapNotNull { entry -> (entry.kind as? PieceKind.Action)?.let { entry.view to it.action } })
        update()
        status(status)
        load(pc)
        shown.forEach { (it.view as? ReadoutTile)?.show(now()) }
        tick()
        host.changed()
    }

    private fun make(piece: ScreenPiece, kind: PieceKind): Shown = when (kind) {
        is PieceKind.Action -> {
            val look = ActionLook.of(kind.action)
            val name = piece.name ?: context.getString(look.label)
            Shown(piece, kind, tile(look.icon, name).apply {
                detail = look.group.note?.let(context::getString)
            }, name)
        }
        is PieceKind.Program -> {
            // The PC sends the name of a program. Without one there is nothing to show but that it is one.
            val name = piece.name ?: context.getString(R.string.screen_program)
            val view = tile(R.drawable.glyph_programs, name, initial = piece.name != null)
            view.detail = context.getString(R.string.screen_opens)
            view.setOnClickListener { openProgram(kind.program, view) }
            Shown(piece, kind, view, name)
        }
        is PieceKind.Tool -> {
            val name = piece.name ?: context.getString(kind.tool.label)
            if (kind.tool == ScreenTool.VOLUME) Shown(piece, kind, VolumeTile(context, name), name)
            else {
                val view = tile(kind.tool.icon, name)
                view.setOnClickListener { tap(view) { host.open(kind.tool) } }
                Shown(piece, kind, view, name)
            }
        }
        is PieceKind.Live -> {
            val name = piece.name ?: context.getString(kind.piece.label)
            Shown(piece, kind, if (kind.piece == LivePiece.PC) PcTile(context, name, host::explainPc)
                else ReadoutTile(context, kind.piece, name), name)
        }
    }

    private fun tile(icon: Int, name: CharSequence, initial: Boolean = false) = PieceTile(context, initial).apply {
        this.icon = icon
        text = name
        onRefused = remote::offline
    }

    /** A tap on a piece that shows a lock offers to ask the PC. */
    private fun tap(view: View, use: () -> Unit) {
        val entry = shown.firstOrNull { it.view === view } ?: return
        if (entry.piece.id !in blockedIds()) return use()
        val permission = entry.kind.permissions.firstOrNull { it !in allowed } ?: return use()
        remote.refused(context.getString(R.string.pc_denied, entry.name), context.getString(R.string.pc_grant, permission),
            permission, entry.name)
    }

    private fun blockedIds(): Set<String> = shown
        .filter { it.piece.blocked && !allowed.containsAll(it.kind.permissions) }
        .map { it.piece.id }.toSet()

    /** The PC allowed it, so the lock goes without waiting for the next screen. */
    fun granted(what: String) {
        allowed += what
        update()
    }

    /** The connection, a lock or the line about a tool changed. */
    fun update() {
        // What the tablet shows while the PC can't be reached is the last screen it got.
        board.alpha = if (online) 1f else DIMMED
        val blocked = if (online) blockedIds() else emptySet()
        for (entry in shown) {
            val view = entry.view as? PieceTile ?: continue
            val kind = entry.kind
            if (kind is PieceKind.Action) continue
            val locked = entry.piece.id in blocked
            view.isEnabled = online
            view.blocked = locked
            view.mark = if (locked) ShardButton.Mark.LOCK else ShardButton.Mark.NONE
            if (kind is PieceKind.Tool) {
                val (note, waits) = host.note(kind.tool)
                view.detail = note
                view.tone = if (waits) Tone.HEAT else Tone.LIVE
            }
            view.contentDescription = when {
                locked -> context.getString(R.string.button_blocked, entry.name)
                view.detail.isNullOrEmpty() -> null
                else -> context.getString(R.string.tile_accessibility, entry.name, view.detail)
            }
        }
        empty.update()
    }

    private fun openProgram(program: String, view: PieceTile) = tap(view) {
        val queue = requests
        val name = view.text.toString()
        if (queue == null) return@tap remote.offline()
        // One program at a time, so that each answer has a name.
        if (opening != null) return@tap
        opening = name
        view.waiting(true)
        queue.submit("screen_open", ScreenOpenRequest(program)) { outcome ->
            if (requests !== queue) return@submit
            opening = null
            view.waiting(false)
            val status = (outcome as? DevOutcome.Reply)?.value
            if (status == ScreenOpenStatus.OPENED) {
                view.succeeded()
                remote.note(context.getString(R.string.programs_opened, name), R.string.programs_opened_hint)
                return@submit
            }
            view.failed()
            fun say(title: Int, hint: Int) = remote.caution(context.getString(title, name), context.getString(hint))
            when (status) {
                null -> remote.refused(context.getString(R.string.pc_denied, name),
                    context.getString(R.string.pc_grant, ScreenPieces.OPEN_PERMISSION), ScreenPieces.OPEN_PERMISSION, name)
                ScreenOpenStatus.UNKNOWN -> say(R.string.programs_gone, R.string.screen_gone_hint)
                ScreenOpenStatus.LOCKED -> say(R.string.programs_locked, R.string.programs_locked_hint)
                else -> say(R.string.programs_failed_open, R.string.programs_failed_open_hint)
            }
        }
    }

    private fun need(kind: PieceKind): Need {
        val (width, height) = when {
            kind is PieceKind.Tool && kind.tool == ScreenTool.VOLUME -> 280 to 100
            kind is PieceKind.Live && kind.piece == LivePiece.PC -> 250 to 150
            kind is PieceKind.Live -> 180 to 100
            else -> 136 to 72
        }
        return Need(container.dp(width), container.dp(height))
    }

    private fun renderTabs(current: ScreenPage?) {
        row.visibility = if (layout.pages.size > 1) View.VISIBLE else View.GONE
        val names = layout.pages.map { it.name }
        // Keep the views while the pages stay the same, so that the tap that selected one can finish.
        if (names != tabs.tag) {
            tabs.tag = names
            tabs.removeAllViews()
            for (name in names) tabs.addView(ShardButton(context).apply {
                form = ShardButton.Form.CHIP
                text = name
                setOnClickListener { this@ScreenView.layout.pages.firstOrNull { it.name == name }?.let(::select) }
            }, LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, container.dp(52)))
        }
        for ((index, name) in names.withIndex()) (tabs.getChildAt(index) as ShardButton).apply {
            chosen = name == current?.name
            glass.energy = if (chosen) .95f else .18f
            glass.redraw()
            if (chosen) post { row.scrollTo((left - row.width / 3).coerceAtLeast(0), 0) }
        }
    }

    fun applyTheme() {
        board.grid.applyTheme()
        for (entry in shown) when (val view = entry.view) {
            is VolumeTile -> {
                view.applyTheme()
                view.level.applyTheme()
            }
            is LiveTile -> view.applyTheme()
            else -> Unit
        }
        built = null
        render()
        tabs.eachShard { it.applyTheme() }
        Look.theme(empty)
    }

    /** The pieces in their rows. It scrolls only when they don't fit. */
    private inner class Board(context: Context) : ScrollView(context) {
        val grid = ShardGrid(context).apply { fills = true }
        var needs = emptyList<Need>()
            set(value) {
                field = value
                grid.plan = null
                requestLayout()
            }

        init {
            isFillViewport = true
            // Says that there is more below, when the pieces don't fit.
            isVerticalFadingEdgeEnabled = true
            setFadingEdgeLength(dp(40))
            addView(grid)
        }

        override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
            val width = MeasureSpec.getSize(widthMeasureSpec) - paddingLeft - paddingRight
            val height = MeasureSpec.getSize(heightMeasureSpec) - paddingTop - paddingBottom
            if (width > 0 && height > 0) grid.plan = arrange(needs, width, height, dp(1), dp(112)).rows
            super.onMeasure(widthMeasureSpec, heightMeasureSpec)
        }
    }

    /** Says how to get a screen, or that this page has nothing. */
    @SuppressLint("ViewConstructor")
    private inner class Empty(context: Context) : LinearLayout(context) {
        private val title: TextView = Look.text(context, R.color.ink, 24f, facet = true).apply {
            gravity = Gravity.CENTER
            id = R.id.screen_title
        }
        private val hint: TextView = Look.text(context, R.color.ink_soft, 16f).apply {
            gravity = Gravity.CENTER
            id = R.id.screen_hint
        }
        private val action = ShardButton(context).apply {
            id = R.id.screen_action
            form = ShardButton.Form.KEY
        }

        init {
            orientation = VERTICAL
            gravity = Gravity.CENTER
            setPadding(dp(24), dp(8), dp(24), dp(24))
            addView(ImageView(context).apply { setImageResource(R.drawable.mark) },
                LayoutParams(dp(132), dp(132)).apply { bottomMargin = dp(18) })
            addView(title)
            addView(hint, LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT).apply { topMargin = dp(8) })
            addView(action, LayoutParams(dp(260), dp(68)).apply { topMargin = dp(22) })
        }

        fun update() {
            val none = layout.pages.isEmpty()
            val paired = host.paired
            val (heading, line, button) = when {
                !none -> Triple(R.string.screen_page_empty, R.string.screen_empty_hint, 0)
                online || layout.version.isNotEmpty() -> Triple(R.string.screen_empty, R.string.screen_empty_hint, 0)
                !paired -> Triple(R.string.screen_unpaired, R.string.screen_unpaired_hint, R.string.pair)
                else -> Triple(R.string.screen_offline, R.string.screen_offline_hint, R.string.connect)
            }
            title.setText(heading)
            hint.setText(line)
            action.visibility = if (button == 0) GONE else VISIBLE
            if (button == 0) return
            action.setText(button)
            action.icon = R.drawable.glyph_link
            action.setOnClickListener { if (button == R.string.pair) host.pair() else host.connect() }
        }
    }

    private companion object {
        const val MINUTE = 60_000L
        const val DIMMED = .6f
    }
}

/** Tells the screen about every touch before its pieces get it. */
class ScreenFrame(context: Context, attrs: android.util.AttributeSet) : LinearLayout(context, attrs) {
    internal var onTouched: (MotionEvent) -> Unit = {}

    override fun dispatchTouchEvent(event: MotionEvent): Boolean {
        onTouched(event)
        return super.dispatchTouchEvent(event)
    }
}
