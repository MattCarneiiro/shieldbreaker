package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.content.SharedPreferences
import android.graphics.Color
import android.graphics.drawable.ColorDrawable
import android.text.Editable
import android.text.InputType
import android.text.TextWatcher
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.BaseAdapter
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ListView
import android.widget.TextView
import java.text.Normalizer
import java.util.Locale

/** The text as the search compares it: without accents and capital letters. */
internal fun searchKey(text: String): String =
    Normalizer.normalize(text, Normalizer.Form.NFD).replace(MARKS, "").lowercase(Locale.ROOT)

private val MARKS = Regex("\\p{Mn}+")

/** Names that start with the query come before those that only have it inside. The order of each part stays. */
internal fun <T> search(items: List<T>, query: String, key: (T) -> String): List<T> {
    val wanted = searchKey(query.trim())
    if (wanted.isEmpty()) return items
    val (start, rest) = items.partition { key(it).startsWith(wanted) }
    return start + rest.filter { wanted in key(it) }
}

/** The pinned programs, kept on the tablet only. */
internal class PinnedPrograms(private val saved: SharedPreferences) {
    fun all(): List<PcProgram> = saved.all.mapNotNull { (id, name) ->
        (name as? String)?.takeIf { PcProgram.validId(id) && PcProgram.validName(it) }?.let { PcProgram(id, it) }
    }

    fun toggle(program: PcProgram) {
        val edit = saved.edit()
        if (saved.contains(program.id)) edit.remove(program.id) else edit.putString(program.id, program.name)
        edit.apply()
    }

    /** A program can get a new name on the PC. It must show under it when the PC is away. */
    fun rename(programs: Collection<PcProgram>) {
        val changed = programs.filter { saved.contains(it.id) && saved.getString(it.id, null) != it.name }
        if (changed.isEmpty()) return
        val edit = saved.edit()
        changed.forEach { edit.putString(it.id, it.name) }
        edit.apply()
    }
}

/**
 * Every program of the Start menu of the PC: a search, the pinned ones and then all of them. Only the rows on the
 * screen exist, because there can be hundreds.
 *
 * The list is read when the screen opens, in pages, and kept while the app runs. A new version replaces it.
 */
internal class ProgramsScreen(
    private val container: LinearLayout,
    private val remote: RemotePanel,
    wide: Boolean,
    /** The pieces that lead here. They show the lock too. */
    private val doors: List<ShardButton>,
    private val onConnect: () -> Unit
) : PcPart {
    private val context: Context = container.context
    private val pins = PinnedPrograms(context.getSharedPreferences("programs", Context.MODE_PRIVATE))
    private val across = ((context.resources.configuration.screenWidthDp - if (wide) 104 else 0) / 270).coerceIn(1, 4)

    private var requests: SmallRequests? = null
    private var visible = false
    private var blocked = false
    private var failed = false

    // Only the answers of the latest reading count.
    private var reading = 0
    private var polls = 0
    private var restarts = 0
    private var list: List<Pair<String, PcProgram>>? = null
    private var version = ""
    private var collected = mutableListOf<PcProgram>()
    private var collecting = ""
    private var opening: PcProgram? = null
    private var warned = false

    private val retry = Runnable { ask(0) }

    internal val field = EditText(context).apply {
        id = R.id.programs_search
        hint = context.getString(R.string.programs_search)
        setSingleLine()
        inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_FILTER or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
        imeOptions = EditorInfo.IME_ACTION_SEARCH or EditorInfo.IME_FLAG_NO_EXTRACT_UI or EditorInfo.IME_FLAG_NO_FULLSCREEN
        setOnEditorActionListener { _, _, _ ->
            hideKeyboard()
            true
        }
    }
    private val clear = ShardButton(context).apply {
        id = R.id.programs_clear
        form = ShardButton.Form.ICON
        icon = R.drawable.glyph_close
        contentDescription = context.getString(R.string.programs_clear)
        visibility = View.GONE
        setOnClickListener { field.setText("") }
    }
    private val title = Look.text(context, R.color.ink, 17f, facet = true).apply { id = R.id.programs_message }
    private val detail = Look.text(context, R.color.ink_soft, 14f)
    private val action = ShardButton(context).apply {
        id = R.id.programs_action
        form = ShardButton.Form.KEY
    }
    private val message = LinearLayout(context).apply {
        orientation = LinearLayout.VERTICAL
        setPadding(dp(8), dp(14), dp(8), dp(6))
        accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
        addView(title)
        addView(detail)
        addView(action, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT)
            .apply { topMargin = dp(10) })
    }

    /** A heading, or the programs of one row. */
    private class Line(val heading: Int = 0, val entries: List<ProgramEntry> = emptyList())

    private var lines = emptyList<Line>()
    private val rows = object : BaseAdapter() {
        override fun getCount() = lines.size
        override fun getItem(position: Int) = lines[position]
        override fun getItemId(position: Int) = position.toLong()
        override fun getViewTypeCount() = 2
        override fun getItemViewType(position: Int) = if (lines[position].heading != 0) 0 else 1
        override fun areAllItemsEnabled() = false
        override fun isEnabled(position: Int) = false

        override fun getView(position: Int, reused: View?, parent: ViewGroup): View {
            val line = lines[position]
            if (line.heading != 0) {
                val heading = reused as TextView? ?: Look.text(context, R.color.ink_soft, 15f, facet = true).apply {
                    setPadding(dp(8), dp(14), dp(8), dp(6))
                    if (android.os.Build.VERSION.SDK_INT >= 28) isAccessibilityHeading = true
                }
                heading.setText(line.heading)
                return heading
            }
            val grid = reused as ShardGrid? ?: ShardGrid(context).apply {
                columns = across
                repeat(across) { addView(ProgramRow(context, ::pin).apply { setOnClickListener { tap(this) } }) }
            }
            for (index in 0 until across) {
                val row = grid.getChildAt(index) as ProgramRow
                val entry = line.entries.getOrNull(index)
                // A place without a program keeps the columns of the row.
                row.visibility = if (entry == null) View.INVISIBLE else View.VISIBLE
                if (entry != null) {
                    row.bind(entry)
                    row.waiting(entry.program.id == opening?.id)
                }
            }
            return grid
        }
    }
    internal val programs = ListView(context).apply {
        id = R.id.programs_list
        divider = null
        selector = ColorDrawable(Color.TRANSPARENT)
        itemsCanFocus = true
        isVerticalScrollBarEnabled = true
        adapter = rows
    }

    init {
        val search = LinearLayout(context).apply {
            gravity = Gravity.CENTER_VERTICAL
            addView(field, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
            addView(clear, LinearLayout.LayoutParams(dp(56), dp(56)).apply { marginStart = dp(6) })
        }
        fun across(height: Int = LinearLayout.LayoutParams.WRAP_CONTENT) =
            LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, height)
        container.addView(search, across().apply { topMargin = container.dp(6) })
        container.addView(message, across())
        container.addView(programs, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
        Look.field(field)
        field.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(text: CharSequence?, start: Int, count: Int, after: Int) = Unit
            override fun onTextChanged(text: CharSequence?, start: Int, before: Int, count: Int) = Unit
            override fun afterTextChanged(text: Editable) {
                clear.visibility = if (text.isEmpty()) View.GONE else View.VISIBLE
                render()
                programs.setSelection(0)
            }
        })
        render()
    }

    override fun attach(requests: SmallRequests) {
        this.requests = requests
        failed = false
        allow(true)
        if (visible) load() else render()
    }

    override fun detach() {
        requests = null
        reading++
        container.removeCallbacks(retry)
        failed = false
        allow(true)
        opening?.let {
            remote.caution(context.getString(R.string.programs_unsure, it.name), context.getString(R.string.programs_unsure_hint))
        }
        opening = null
        render()
    }

    fun opened() {
        visible = true
        programs.setSelection(0)
        load()
    }

    fun closed() {
        visible = false
        container.removeCallbacks(retry)
        hideKeyboard()
        field.setText("")
    }

    fun applyTheme() {
        Look.field(field)
        // The rows that wait to be used again keep their picture of the old theme.
        programs.adapter = rows
    }

    private fun load() {
        failed = false
        polls = 0
        restarts = 0
        ask(0)
        render()
    }

    private fun ask(from: Int) {
        val queue = requests ?: return
        container.removeCallbacks(retry)
        val mine = if (from == 0) ++reading else reading
        queue.submit("programs_list", ProgramsListRequest(from)) { outcome ->
            if (requests === queue && mine == reading) listed(from, outcome)
        }
    }

    private fun listed(from: Int, outcome: DevOutcome<ProgramPage>) {
        val page = (outcome as? DevOutcome.Reply)?.value ?: run {
            // The screen itself says it, with a button to ask.
            allow(false)
            return render()
        }
        allow(true)
        when (page.status) {
            // The PC reads its Start menu for a few seconds.
            ProgramListStatus.LOADING ->
                if (++polls > MOST_POLLS) failed = true else if (visible) container.postDelayed(retry, POLL_MILLIS)
            ProgramListStatus.FAILED -> failed = true
            ProgramListStatus.OK -> collect(from, page)
        }
        render()
    }

    private fun collect(from: Int, page: ProgramPage) {
        if (from == 0) {
            // The same list as before needs no more pages.
            if (list != null && page.version == version) return
            collecting = page.version
            collected = mutableListOf()
        } else if (page.version != collecting) {
            // The list of the PC changed between two pages.
            if (++restarts > MOST_RESTARTS) failed = true else ask(0)
            return
        }
        collected += page.programs
        if (collected.size < page.total) return ask(collected.size)
        version = collecting
        list = collected.distinctBy { it.id }.map { searchKey(it.name) to it }.sortedBy { it.first }
        pins.rename(collected)
        collected = mutableListOf()
    }

    private fun explainBlocked() {
        warned = true
        remote.refused(context.getString(R.string.programs_blocked), context.getString(R.string.programs_blocked_hint), GRANT,
            context.getString(R.string.programs_title))
    }

    /** The PC just allowed it, so the list comes without a tap. */
    fun granted(what: String) {
        if (what != GRANT) return
        allow(true)
        if (visible) load() else render()
    }

    private fun allow(allowed: Boolean) {
        blocked = !allowed
        if (allowed && warned) remote.leave()
        if (allowed) warned = false
        for (door in doors) {
            door.blocked = blocked
            door.mark = if (blocked) ShardButton.Mark.LOCK else ShardButton.Mark.NONE
            door.contentDescription = if (blocked) context.getString(R.string.button_blocked, door.text) else null
        }
    }

    private fun pin(entry: ProgramEntry) {
        pins.toggle(entry.program)
        render()
    }

    private fun tap(row: ProgramRow) {
        val entry = row.entry ?: return
        val queue = requests
        val name = entry.program.name
        fun say(title: Int, hint: Int) = remote.caution(context.getString(title, name), context.getString(hint))
        when {
            queue == null -> remote.offline()
            blocked -> explainBlocked()
            entry.state == ProgramState.GONE -> say(R.string.programs_gone, R.string.programs_gone_hint)
            entry.state == ProgramState.AWAY -> say(R.string.programs_wait, R.string.programs_wait_hint)
            // One program at a time, so that each answer has a name.
            opening == null -> {
                opening = entry.program
                hideKeyboard()
                row.waiting(true)
                queue.submit("programs_open", ProgramOpenRequest(entry.program.id)) { outcome ->
                    if (requests === queue) answered(entry.program, outcome)
                }
            }
        }
    }

    private fun answered(program: PcProgram, outcome: DevOutcome<ProgramOpenStatus>) {
        opening = null
        val status = (outcome as? DevOutcome.Reply)?.value
        val row = shown(program.id)
        row?.waiting(false)
        if (status == ProgramOpenStatus.OPENED) {
            row?.succeeded()
            remote.note(context.getString(R.string.programs_opened, program.name), R.string.programs_opened_hint)
            return
        }
        row?.failed()
        fun say(title: Int, hint: Int) = remote.caution(context.getString(title, program.name), context.getString(hint))
        when (status) {
            null -> {
                allow(false)
                if (visible) explainBlocked()
                render()
            }
            ProgramOpenStatus.UNKNOWN -> {
                say(R.string.programs_gone, R.string.programs_read_again)
                // The same version would keep the old list.
                version = ""
                load()
            }
            ProgramOpenStatus.LOCKED -> say(R.string.programs_locked, R.string.programs_locked_hint)
            else -> say(R.string.programs_failed_open, R.string.programs_failed_open_hint)
        }
    }

    /** The row of a program, if it is on the screen. */
    private fun shown(id: String): ProgramRow? = (0 until programs.childCount).asSequence()
        .mapNotNull { programs.getChildAt(it) as? ShardGrid }
        .flatMap { grid -> (0 until grid.childCount).asSequence().map { grid.getChildAt(it) as ProgramRow } }
        .firstOrNull { it.visibility == View.VISIBLE && it.entry?.program?.id == id }

    private fun hideKeyboard() {
        field.clearFocus()
        context.getSystemService(InputMethodManager::class.java).hideSoftInputFromWindow(field.windowToken, 0)
    }

    private fun render() {
        val connected = requests != null
        val all = list.takeIf { connected && !blocked }
        val known = all?.associate { it.second.id to it.second }
        fun entry(program: PcProgram, pinned: Boolean): ProgramEntry {
            val now = known?.get(program.id)
            return ProgramEntry(now ?: program, pinned, when {
                blocked -> ProgramState.BLOCKED
                known == null -> ProgramState.AWAY
                now == null -> ProgramState.GONE
                else -> ProgramState.OPENS
            })
        }
        val pinned = pins.all().map { searchKey(known?.get(it.id)?.name ?: it.name) to it }.sortedBy { it.first }
        val pinnedIds = pinned.map { it.second.id }.toSet()
        val query = field.text.toString().trim()
        val first = search(pinned, query) { it.first }.map { entry(it.second, true) }
        // A search shows each program once. Without one, the whole list keeps the pinned ones in their places.
        val others = search(all.orEmpty(), query) { it.first }
            .filter { query.isEmpty() || it.second.id !in pinnedIds }
            .map { entry(it.second, it.second.id in pinnedIds) }
        val next = mutableListOf<Line>()
        fun add(heading: Int, entries: List<ProgramEntry>) {
            if (entries.isEmpty()) return
            next += Line(heading)
            entries.chunked(across).forEach { next += Line(entries = it) }
        }
        add(R.string.programs_pinned, first)
        if (pinned.isEmpty() && others.isNotEmpty() && query.isEmpty()) next += Line(R.string.programs_pin_hint)
        add(if (query.isEmpty()) R.string.programs_all else R.string.programs_found, others)
        lines = next
        rows.notifyDataSetChanged()

        when {
            !connected -> say(R.string.not_connected, R.string.programs_offline_hint, R.string.connect, R.drawable.glyph_link, onConnect)
            // The PC answers at once when it was allowed there meanwhile.
            blocked -> say(R.string.programs_blocked, R.string.programs_blocked_hint, R.string.ask_pc, R.drawable.glyph_pc) {
                remote.onAsk?.invoke(GRANT, context.getString(R.string.programs_title))
            }
            failed -> say(R.string.programs_failed, R.string.programs_failed_hint, R.string.programs_retry,
                R.drawable.glyph_refresh, ::load)
            all == null -> say(R.string.programs_loading, R.string.programs_loading_hint)
            all.isEmpty() && first.isEmpty() -> say(R.string.programs_empty, R.string.programs_empty_hint)
            first.isEmpty() && others.isEmpty() -> say(context.getString(R.string.programs_no_match, query),
                context.getString(R.string.programs_no_match_hint))
            else -> message.visibility = View.GONE
        }
    }

    private fun say(heading: Int, hint: Int, button: Int = 0, icon: Int = 0, onTap: () -> Unit = {}) =
        say(context.getString(heading), context.getString(hint), button, icon, onTap)

    private fun say(heading: String, hint: String, button: Int = 0, icon: Int = 0, onTap: () -> Unit = {}) {
        message.visibility = View.VISIBLE
        // The same words again would be read aloud again.
        if (title.text.toString() != heading) title.text = heading
        if (detail.text.toString() != hint) detail.text = hint
        action.visibility = if (button == 0) View.GONE else View.VISIBLE
        if (button != 0) {
            action.setText(button)
            action.icon = icon
            action.setOnClickListener { onTap() }
        }
    }

    private companion object {
        const val GRANT = "app.open"
        const val POLL_MILLIS = 700L
        // About half a minute.
        const val MOST_POLLS = 40
        const val MOST_RESTARTS = 3
    }
}
