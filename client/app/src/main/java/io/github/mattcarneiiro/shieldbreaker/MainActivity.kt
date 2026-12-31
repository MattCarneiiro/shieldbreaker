package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.res.Configuration
import android.os.Build
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.view.View
import android.widget.RadioGroup
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.RadioButton
import android.widget.ScrollView
import android.text.InputFilter
import java.net.InetAddress
import android.os.Bundle
import android.widget.Button
import android.widget.CheckBox
import android.widget.ProgressBar
import android.widget.TextView
import kotlin.concurrent.thread

class MainActivity : Activity() {
    private val counts = mutableMapOf<Pad, Int>()
    private lateinit var buttons: Map<Pad, PadButton>
    private lateinit var progress: ProgressBar
    private lateinit var label: TextView
    private lateinit var reset: Button
    internal lateinit var indicator: ConnectionIndicator
    internal lateinit var remote: RemotePanel
    internal lateinit var projects: ProjectPicker
    internal lateinit var devMenu: DevMenu
    internal lateinit var notices: AgentNotices
    private lateinit var fullscreen: Fullscreen
    private lateinit var connectionButtons: List<Button>
    private var activeProbe: ProbeConnection? = null
    private var session: ReconnectSession? = null
    private lateinit var connect: ShardButton
    private var lastAddress = ""
    private lateinit var choice: ConnectionChoice
    internal var link = PcLink { probe, wifi, events -> pairedLink(probe, wifi, events) }
    private enum class Screen { DECK, TOUCH, TOOLS, CONTROL, ADD, PROJECTS, AGENTS, INPUT, PROGRAMS }
    private var screen = Screen.DECK
    private lateinit var pages: DeckPages
    // The connection worker reads the opt-in before each state request.
    @Volatile private var automaticProfiles = false
    private var activeProfile: String? = null
    private lateinit var layoutStore: DeckLayoutStore
    private val layoutTransfer = LayoutTransfer(this, { DeckLayoutFile.Content(pages, palette) }, ::replaceLayout)
    private lateinit var widgets: WidgetPanel
    private lateinit var dock: DockView
    private lateinit var tabs: PageTabs
    private lateinit var control: ControlScreen
    private lateinit var catalogue: AddScreen
    private lateinit var agents: AgentScreen
    internal lateinit var input: InputScreen
    internal lateinit var programs: ProgramsScreen
    /** What asks the PC by itself. Add a part when its screen is built. */
    internal val parts = mutableListOf<PcPart>()
    internal lateinit var volume: VolumeControl
    private lateinit var slots: PcSlots
    /** A screen calls its ask to have the PC allow something. */
    internal lateinit var permissions: PermissionAsk
    // Where the mouse and keyboard or the programs were opened, because Back leads there.
    private var openedFrom = Screen.DECK
    private lateinit var projectPanels: List<ProjectPanel>
    private lateinit var agentPanel: AgentPanel
    // One reading of the PC for the panel of Control and the widget.
    private val pcStatus = PcStatusReader()
    private lateinit var pcPanel: PcStatusPanel
    private var wide = false

    // A tap on a button of the page changes it instead of using it.
    private var editing = false
    private var palette = DeckTheme.ORIGINAL
    private var unregisterBack: (() -> Unit)? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        automaticProfiles = savedInstanceState?.getBoolean(STATE_AUTOMATIC_PROFILES) ?: false
        setContentView(R.layout.activity_main)
        layoutStore = DeckLayoutStore(this)
        val layout = layoutStore.load()
        val legacyPages = savedInstanceState?.getBundle("pages")
        palette = layout?.theme ?: DeckTheme.restore(savedInstanceState?.getString("deck_theme"))
        pages = DeckPages(layout?.pages ?: legacyPages, getString(R.string.page_home))
        if (layout == null && legacyPages != null) layoutStore.save(pages, palette)
        DeckTheme.current = palette
        // The plate covers the whole window. A second background below it would be painted in every frame.
        window.setBackgroundDrawable(null)
        wide = resources.configuration.orientation == Configuration.ORIENTATION_LANDSCAPE
        findViewById<View>(R.id.choose_theme).setOnClickListener { chooseTheme() }
        findViewById<View>(R.id.pages).setOnClickListener { choosePage() }
        findViewById<View>(R.id.layout_file).setOnClickListener { layoutTransfer.choose() }
        fullscreen = Fullscreen(window, findViewById(R.id.fullscreen),
            savedInstanceState?.getBoolean(STATE_FULLSCREEN, true) ?: true)

        widgets = WidgetPanel(findViewById(R.id.widget_controls), onRemove = ::confirmRemoveWidget)
        indicator = ConnectionIndicator(findViewById(R.id.connection), findViewById(R.id.check_result))
        indicator.onChange = widgets::update
        indicator.reset()
        val unresolved = savedInstanceState?.getString(STATE_UNRESOLVED)
        remote = RemotePanel(this, RemoteAction.entries.firstOrNull { it.id == unresolved })
        choice = ConnectionChoice(this)
        lastAddress = choice.wifi?.hostAddress.orEmpty()
        projects = ProjectPicker(findViewById(R.id.projects))
        projects.onRemember = { choice.project = it }
        projects.glances = true
        devMenu = DevMenu(findViewById(R.id.dev_menu), DevMenu.TOOLS, projects)
        projects.onViewChanges = { GitChangesScreen(devMenu, it, projects::showGitStatus).show() }
        notices = AgentNotices(this, devMenu)
        buildScreens()
        connectionButtons = listOf(R.id.test_usb, R.id.identify, R.id.pair, R.id.pc_address, R.id.verify, R.id.wifi)
            .map { findViewById(it) }
        connect = findViewById(R.id.wifi)
        connect.setOnClickListener {
            if (session == null) return@setOnClickListener openConnection()
            choice.automatic = false
            disconnect()
        }
        findViewById<Button>(R.id.pc_address).setOnClickListener { connectionDialog() }
        findViewById<Button>(R.id.test_usb).setOnClickListener { checkConnection(Action.HELLO) }
        findViewById<Button>(R.id.identify).setOnClickListener { checkConnection(Action.IDENTIFY) }
        findViewById<Button>(R.id.verify).setOnClickListener { checkConnection(Action.VERIFY) }
        findViewById<Button>(R.id.pair).setOnClickListener { pairingDialog() }

        progress = findViewById(R.id.progress)
        progress.max = Pad.entries.size
        label = findViewById(R.id.progress_label)
        reset = findViewById(R.id.reset)
        reset.setOnClickListener {
            counts.clear()
            render()
        }
        buttons = Pad.entries.associateWith { pad ->
            val saved = savedInstanceState?.getInt(pad.actionId) ?: 0
            if (saved > 0) counts[pad] = saved
            findViewById<PadButton>(pad.viewId).apply { bind(pad, ::activatePad) }
        }
        render()
        if (savedInstanceState?.getString(STATE_OPENED_FROM) == Screen.CONTROL.name) openedFrom = Screen.CONTROL
        val savedScreen = savedInstanceState?.getString(STATE_SCREEN)
        show(Screen.entries.firstOrNull { it.name == savedScreen } ?: Screen.DECK)
        applyTheme(palette)
    }

    private fun openConnection() {
        if (choice.automatic == null) connectionDialog() else connectByItself()
    }

    private fun buildScreens() {
        dock = findViewById(R.id.dock)
        for ((place, target) in listOf(dock.home to Screen.DECK, dock.control to Screen.CONTROL,
            dock.projects to Screen.PROJECTS, dock.agents to Screen.AGENTS)) place.setOnClickListener { show(target) }
        dock.add.setOnClickListener { show(if (screen == Screen.ADD) Screen.DECK else Screen.ADD) }
        findViewById<View>(R.id.open_touch).setOnClickListener { show(Screen.TOUCH) }
        findViewById<View>(R.id.open_tools).setOnClickListener { show(if (screen == Screen.TOOLS) Screen.DECK else Screen.TOOLS) }
        findViewById<View>(R.id.back_to_deck).setOnClickListener { back() }
        tabs = PageTabs(findViewById(R.id.tabs), ::openPage)
        findViewById<View>(R.id.edit_page).setOnClickListener {
            editing = !editing
            show(Screen.DECK)
        }
        findViewById<View>(R.id.fill_page).setOnClickListener { show(Screen.ADD) }
        findViewById<View>(R.id.add_target).setOnClickListener { chooseTarget() }
        findViewById<View>(R.id.add_page).setOnClickListener { editPage(false) }
        input = InputScreen(findViewById(R.id.input_screen), remote, wide)
        permissions = PermissionAsk(remote).also(parts::add)
        remote.onAsk = permissions::ask
        devMenu.onAskPc = permissions::ask
        permissions.onAllowed += remote::granted
        permissions.onAllowed += input::granted
        for (id in listOf(R.id.open_input, R.id.control_input)) findViewById<View>(id).setOnClickListener {
            openedFrom = screen
            show(Screen.INPUT)
        }
        val doors = listOf<ShardButton>(findViewById(R.id.open_programs), findViewById(R.id.control_programs))
        programs = ProgramsScreen(findViewById(R.id.programs_screen), remote, wide, doors, ::openConnection)
        parts.add(programs)
        for (door in doors) door.setOnClickListener {
            openedFrom = screen
            show(Screen.PROGRAMS)
        }
        slots = PcSlots(::showSlots)
        parts.add(slots)
        remote.slots = slots
        remote.onGrants = slots::ask
        control = ControlScreen(findViewById(R.id.control_groups), remote, wide)
        volume = VolumeControl(listOf(findViewById(R.id.level), findViewById(R.id.control_level)), remote)
        parts += volume
        remote.onExecuted = { if (it in VOLUME_KEYS) volume.changedOnPc() }
        val explain = {
            if (pcStatus.state == PcState.Blocked)
                remote.refused(getString(R.string.pc_blocked), getString(R.string.pc_blocked_allow), PcStatusReader.GRANT,
                    getString(R.string.widget_pcload))
            else remote.offline()
        }
        pcPanel = PcStatusPanel(findViewById(R.id.control_groups), explain)
        widgets.onExplain = explain
        pcStatus.onChange = {
            pcPanel.update(it)
            widgets.load(it)
        }
        parts += pcStatus
        permissions.onAllowed += programs::granted
        permissions.onAllowed += volume::granted
        permissions.onAllowed += pcStatus::granted
        catalogue = AddScreen(findViewById(R.id.catalogue), wide, ::addAction, ::addWidget)
        ProjectScreen(findViewById(R.id.project_tools), devMenu, wide)
        projectPanels = listOf(R.id.home_project, R.id.project_panel).map {
            // The Projects screen has the button that opens the list. The first screen needs its own.
            ProjectPanel(findViewById(it), projects, devMenu, it == R.id.home_project, ::openConnection)
        }
        agentPanel = AgentPanel(findViewById(R.id.home_agents), notices, devMenu) { show(Screen.AGENTS) }
        agents = AgentScreen(findViewById(R.id.agent_screen), devMenu, ::openConnection)
        projects.onChange = { projectPanels.forEach { it.update() } }
        notices.onChange = { agentPanel.update() }
        devMenu.onConnection = {
            agentPanel.update()
            agents.connection()
        }
    }

    private fun showSlots() {
        remote.slotsChanged()
        control.name(pages, slots)
        when (screen) {
            Screen.DECK -> renderCustomButtons()
            Screen.ADD -> renderCatalogue()
            else -> Unit
        }
    }

    private fun openPage(page: DeckPage) {
        val old = pages.pages.indexOf(displayedPage())
        editing = false
        automaticProfiles = false
        activeProfile = null
        pages.select(page)
        showUpdatedDeck()
        val step = (pages.pages.indexOf(page) - old).coerceIn(-1, 1)
        for (id in listOf(R.id.custom_controls, R.id.widget_controls, R.id.empty_page)) enter(findViewById(id), step)
    }

    /** New content comes from where the finger pointed, and is there at once: only its last steps move. */
    private fun enter(view: View, direction: Int = 0) {
        if (!view.isLaidOut || view.visibility != View.VISIBLE) return
        view.animate().cancel()
        // Each piece fades by itself. Otherwise the tablet paints the screen into a buffer first, in every frame.
        view.forceHasOverlappingRendering(false)
        view.alpha = .25f
        view.translationX = view.dp(26).toFloat() * direction
        view.translationY = if (direction == 0) view.dp(12).toFloat() else 0f
        view.animate().alpha(1f).translationX(0f).translationY(0f).setDuration(200).setInterpolator(Motion.out).start()
    }

    private fun back() = show(when (screen) {
        Screen.TOUCH -> Screen.TOOLS
        Screen.INPUT, Screen.PROGRAMS -> openedFrom
        else -> Screen.DECK
    })

    private fun chooseTheme() {
        val options = DeckTheme.entries.map { getString(it.label) }.toTypedArray()
        GlassDialog(this).setTitle(R.string.theme)
            .setSingleChoiceItems(options, palette.ordinal) { dialog, index ->
                dialog.dismiss()
                applyTheme(DeckTheme.entries[index])
                layoutStore.save(pages, palette)
            }.show()
    }

    private fun replaceLayout(content: DeckLayoutFile.Content) {
        pages = content.pages
        applyTheme(content.theme)
        showUpdatedDeck()
    }

    @Deprecated("Platform Activity result callback")
    @Suppress("DEPRECATION")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        layoutTransfer.onResult(requestCode, resultCode, data)
    }

    private fun showUpdatedDeck() {
        layoutStore.save(pages, palette)
        show(Screen.DECK)
    }

    private fun displayedPage(): DeckPage =
        pages.pages.firstOrNull {
            automaticProfiles && it != pages.home && it.name.equals(activeProfile, ignoreCase = true)
        } ?: pages.selected

    internal fun updateContextProfile(name: String?) {
        val previous = displayedPage()
        activeProfile = name.takeIf { automaticProfiles }
        if (screen == Screen.DECK && previous != displayedPage()) show(Screen.DECK)
    }

    @Suppress("DEPRECATION")
    private fun applyTheme(theme: DeckTheme) {
        palette = theme
        DeckTheme.current = theme
        window.statusBarColor = role(R.color.shell_low)
        window.navigationBarColor = role(R.color.canvas)
        val plate = findViewById<PlateLayout>(R.id.plate)
        plate.applyTheme()
        Look.theme(plate)
        findViewById<CrackedColumn>(R.id.content).applyTheme()
        dock.applyTheme()
        buttons.values.forEach { it.applyTheme() }
        indicator.applyTheme()
        notices.applyTheme()
        remote.applyTheme()
        widgets.applyTheme()
        pcPanel.applyTheme()
        input.applyTheme()
        programs.applyTheme()
        volume.applyTheme()
        renderCustomButtons()
    }

    // Navigation stays in one Activity so it never closes or recreates the paired socket.
    private fun show(destination: Screen) {
        val onDeck = destination == Screen.DECK
        if (onDeck) {
            unregisterBack?.invoke()
            unregisterBack = null
        } else if (Build.VERSION.SDK_INT >= 33 && unregisterBack == null) {
            val callback = android.window.OnBackInvokedCallback { back() }
            onBackInvokedDispatcher.registerOnBackInvokedCallback(
                android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT, callback)
            unregisterBack = { onBackInvokedDispatcher.unregisterOnBackInvokedCallback(callback) }
        }
        val previous = screen
        screen = destination
        if (!onDeck) editing = false
        val panels = mapOf(Screen.DECK to R.id.deck, Screen.CONTROL to R.id.control_screen, Screen.ADD to R.id.add_screen,
            Screen.PROJECTS to R.id.project_screen, Screen.AGENTS to R.id.agent_screen, Screen.TOOLS to R.id.tools,
            Screen.TOUCH to R.id.test_panel, Screen.INPUT to R.id.input_screen, Screen.PROGRAMS to R.id.programs_screen)
        for ((where, id) in panels) findViewById<View>(id).visibility = if (where == screen) View.VISIBLE else View.GONE
        volume.screenChanged()
        dock.choose(when (screen) {
            Screen.DECK -> dock.home
            Screen.CONTROL -> dock.control
            Screen.PROJECTS -> dock.projects
            Screen.AGENTS -> dock.agents
            Screen.INPUT, Screen.PROGRAMS -> if (openedFrom == Screen.CONTROL) dock.control else dock.home
            else -> null
        }, screen == Screen.ADD, previous != screen)
        when (screen) {
            Screen.DECK -> renderPage()
            Screen.CONTROL -> control.name(pages, slots)
            Screen.ADD -> renderCatalogue()
            Screen.PROJECTS -> projects.glance()
            Screen.AGENTS -> agents.load()
            Screen.INPUT -> input.opened()
            Screen.PROGRAMS -> programs.opened()
            else -> Unit
        }
        pcStatus.wanted = screen == Screen.CONTROL ||
            screen == Screen.DECK && DeckWidget.PCLOAD in pages.widgetsOn(displayedPage())
        findViewById<TextView>(R.id.deck_title).text = when (screen) {
            Screen.DECK -> displayedPage().name
            Screen.CONTROL -> getString(R.string.place_control)
            Screen.ADD -> getString(R.string.place_add)
            Screen.PROJECTS -> getString(R.string.place_projects)
            Screen.AGENTS -> getString(R.string.place_agents)
            Screen.TOOLS -> getString(R.string.settings)
            Screen.TOUCH -> getString(R.string.title)
            Screen.INPUT -> getString(R.string.input_short)
            Screen.PROGRAMS -> getString(R.string.programs_title)
        }
        val below = screen == Screen.TOOLS || screen == Screen.TOUCH || screen == Screen.INPUT || screen == Screen.PROGRAMS
        findViewById<View>(R.id.back_to_deck).visibility = if (below) View.VISIBLE else View.GONE
        findViewById<View>(R.id.brand).visibility = if (below) View.GONE else View.VISIBLE
        findViewById<CrackedColumn>(R.id.content).invalidate()
        if (previous == screen) return
        remote.leave()
        if (previous == Screen.INPUT) leaveInput()
        if (previous == Screen.PROGRAMS) programs.closed()
        findViewById<View>(R.id.panel_scroll).scrollTo(0, 0)
        enter(findViewById(panels.getValue(screen)))
        when {
            below -> findViewById<View>(if (previous == Screen.TOUCH) R.id.open_touch else R.id.back_to_deck).requestFocus()
            previous == Screen.TOOLS && onDeck -> findViewById<View>(R.id.open_tools).requestFocus()
        }
    }

    /** The keyboard of the tablet belongs to the field that is gone. */
    private fun leaveInput() {
        input.closed()
        val field = input.field
        field.clearFocus()
        getSystemService(android.view.inputmethod.InputMethodManager::class.java)
            .hideSoftInputFromWindow(field.windowToken, 0)
    }

    private fun renderPage() {
        val page = displayedPage()
        val own = page != pages.home
        findViewById<View>(R.id.home_remote).visibility = if (own) View.GONE else View.VISIBLE
        val editable = own && page == pages.selected
        if (!editable) editing = false
        tabs.show(pages.pages, page)
        findViewById<ShardButton>(R.id.edit_page).apply {
            visibility = if (editable) View.VISIBLE else View.GONE
            setText(if (editing) R.string.page_done else R.string.edit_button)
            icon = if (editing) R.drawable.glyph_check else R.drawable.glyph_edit
        }
        val empty = own && pages.buttonsOn(page).isEmpty() && pages.widgetsOn(page).isEmpty()
        findViewById<View>(R.id.empty_page).visibility = if (empty) View.VISIBLE else View.GONE
        widgets.render(if (own) pages.widgetsOn(page) else emptyList(), editing)
        renderCustomButtons()
    }

    /** The first page belongs to the app, so that a new user has something to tap. */
    private val starters get() = listOf(RemoteAction.OPEN_NOTEPAD, RemoteAction.OPEN_CALCULATOR, RemoteAction.FIND,
        RemoteAction.SELECT_ALL).map { DeckButton(getString(ActionLook.of(it).label), it) }

    private fun renderCustomButtons() {
        val page = displayedPage()
        val grid = findViewById<ShardGrid>(R.id.custom_controls)
        val entries = if (page == pages.home) starters else pages.buttonsOn(page)
        grid.removeAllViews()
        grid.visibility = if (entries.isEmpty()) View.GONE else View.VISIBLE
        grid.columns = when {
            entries.size == 4 && !editing -> if (wide) 2 else 4
            else -> 3
        }
        val controls = mutableListOf<Pair<View, RemoteAction>>()
        for ((index, config) in entries.withIndex()) {
            val look = ActionLook.of(config.action)
            val label = getString(look.label)
            val name = slots.label(config, label)
            val tile = ShardButton(this).apply {
                tag = buttonTag(index)
                icon = look.icon
                text = name
                glass.energy = .55f
                if (!name.equals(label, ignoreCase = true)) detail = label
            }
            grid.addView(tile)
            if (editing) {
                tile.mark = ShardButton.Mark.EDIT
                tile.contentDescription = getString(R.string.edit_named_button, name)
                tile.setOnClickListener { editButton(index) }
            } else {
                controls.add(tile to config.action)
                if (page == pages.selected && page != pages.home) tile.setOnLongClickListener {
                    editButton(index)
                    true
                }
            }
        }
        if (editing) grid.addView(ShardButton(this).apply {
            tag = ADD_TAG
            icon = R.drawable.glyph_plus
            setText(R.string.add_this)
            glass.energy = .8f
            setOnClickListener { show(Screen.ADD) }
        })
        remote.bindCustom(controls)
    }

    // Rebuilding the tiles drops focus, so D-pad users land back on the control they worked with.
    private fun focusCustom(index: Int?) {
        val grid = findViewById<ShardGrid>(R.id.custom_controls)
        (index?.let { grid.findViewWithTag<View>(buttonTag(it)) } ?: grid.getChildAt(0)
            ?: findViewById(R.id.fill_page)).requestFocus()
    }

    private fun buttonTag(index: Int) = "button_$index"

    // The catalogue ---------------------------------------------------------------------------------------------

    private fun renderCatalogue() {
        findViewById<ShardButton>(R.id.add_target).apply {
            val own = pages.selected != pages.home
            text = getString(R.string.add_target, if (own) pages.selected.name else getString(R.string.page_first))
            detail = getString(R.string.add_target_change)
            isEnabled = own || pages.pages.size > 1
        }
        catalogue.mark(pages, slots)
    }

    private fun chooseTarget() {
        val own = pages.pages.drop(1)
        GlassDialog(this).setTitle(R.string.add_target_title)
            .setSingleChoiceItems(own.map { it.name }.toTypedArray(), own.indexOf(pages.selected)) { dialog, index ->
                dialog.dismiss()
                pages.select(own[index])
                layoutStore.save(pages, palette)
                renderCatalogue()
            }.setNegativeButton(android.R.string.cancel, null).show()
    }

    /** Home can't hold buttons of the user, so the first one makes a page for itself. */
    private fun ensurePage() {
        // What is added must be on the page that the user sees next.
        automaticProfiles = false
        activeProfile = null
        if (pages.selected != pages.home) return
        val first = pages.pages.getOrNull(1)
        if (first != null) return pages.select(first)
        pages.create(getString(R.string.page_first))
    }

    private fun addAction(action: RemoteAction) {
        ensurePage()
        val there = pages.buttons.indexOfFirst { it.action == action }
        if (there >= 0) return editButton(there)
        val name = defaultName(action)
        // The button keeps the name of the app and shows the one of the PC, which never goes to the disk.
        if (pages.saveButton(null, name, action))
            added(slots.name(action) ?: name, findViewById<View>(R.id.catalogue).findViewWithTag(action))
    }

    /** The label of the action, with a number when another button of the page has it. */
    private fun defaultName(action: RemoteAction, except: Int? = null): String {
        val label = getString(ActionLook.of(action).label)
        return generateSequence(1) { it + 1 }.map { if (it == 1) label else "$label $it" }.first { name ->
            pages.buttons.withIndex().none { (index, button) -> index != except && button.name.equals(name, ignoreCase = true) }
        }
    }

    private fun addWidget(widget: DeckWidget) {
        ensurePage()
        if (widget in pages.widgets) return confirmRemoveWidget(widget)
        pages.addWidget(widget)
        added(getString(WidgetPanel.title(widget)), findViewById<View>(R.id.catalogue).findViewWithTag(widget))
    }

    private fun added(name: String, tile: ShardButton) {
        layoutStore.save(pages, palette)
        renderCatalogue()
        tile.succeeded()
        remote.note(getString(R.string.added, name, pages.selected.name), R.string.add_hint)
    }

    /** Shows what changed where the user is: on the page or in the catalogue. */
    private fun showChange(index: Int?) {
        layoutStore.save(pages, palette)
        show(screen)
        if (screen == Screen.DECK) focusCustom(index)
    }

    private fun confirmRemoveWidget(widget: DeckWidget) {
        GlassDialog(this)
            .setMessage(getString(R.string.remove_widget_confirm, getString(WidgetPanel.title(widget))))
            .setNegativeButton(android.R.string.cancel, null)
            .setPositiveButton(R.string.remove_button) { _, _ ->
                pages.removeWidget(widget)
                showChange(null)
            }.show()
    }

    private fun editButton(index: Int) {
        val config = pages.buttons[index]
        val label = getString(ActionLook.of(config.action).label)
        val shown = slots.label(config, label)
        // What the PC called its slots when the editor opened. A lost connection must not turn an offer into a name.
        val offers = RemoteAction.entries.associateWith(slots::suggestion)
        // The name of the PC is offered while the button has no name of the user.
        val offered = offers[config.action]?.takeIf { isDefaultName(config.name, label) }
        val name = EditText(this).apply {
            id = R.id.button_input
            setSingleLine()
            filters = arrayOf(InputFilter.LengthFilter(DeckPages.MAX_BUTTON_NAME))
            hint = getString(R.string.button_name)
            setText(offered ?: config.name)
        }
        val choices = RadioGroup(this)
        for (action in RemoteAction.entries) {
            if (action != config.action && slots.missing(action)) continue
            val option = RadioButton(this).apply {
                id = View.generateViewId()
                tag = action
                val generic = getString(action.optionLabel)
                text = slots.name(action)?.let { getString(R.string.slot_option, generic, it) } ?: generic
            }
            choices.addView(option)
            if (action == config.action) choices.check(option.id)
        }
        // A name that only follows the action changes with it.
        var chosen = config.action
        choices.setOnCheckedChangeListener { _, id ->
            val next = choices.findViewById<RadioButton>(id).tag as RemoteAction
            val before = offers[chosen]
            val after = offers[next]
            val text = name.text.toString()
            val follows = if (before != null) text == before
                else isDefaultName(text, getString(ActionLook.of(chosen).label))
            if (follows && (before != null || after != null))
                name.setText(after ?: getString(ActionLook.of(next).label))
            chosen = next
        }
        val form = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20), dp(8), dp(20), dp(8))
            addView(name)
            addView(choices)
        }
        val scroll = ScrollView(this).apply { addView(form) }
        val builder = GlassDialog(this)
            .setTitle(getString(R.string.edit_named_button, shown))
            .setView(scroll).setNegativeButton(android.R.string.cancel, null)
            .setPositiveButton(android.R.string.ok, null)
        builder.setNeutralButton(R.string.remove_button) { _, _ ->
            GlassDialog(this).setMessage(getString(R.string.remove_named_button, shown))
                .setNegativeButton(android.R.string.cancel, null)
                .setPositiveButton(R.string.remove_button) { _, _ ->
                    pages.removeButton(index)
                    showChange(null)
                }.show()
        }
        val dialog = builder.show()
        // The list is long, so it opens at the action of this button.
        scroll.post { scroll.scrollTo(0, (choices.findViewById<View>(choices.checkedRadioButtonId).top - scroll.height / 3).coerceAtLeast(0)) }
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
            val action = choices.findViewById<RadioButton>(choices.checkedRadioButtonId).tag as RemoteAction
            val typed = name.text.toString()
            // Keeping the offered name means to follow the PC.
            val kept = if (typed.trim() == offers[action]) defaultName(action, index) else typed
            if (pages.saveButton(index, kept, action)) {
                dialog.dismiss()
                showChange(index)
            } else name.error = getString(R.string.button_invalid, DeckPages.MAX_BUTTON_NAME)
        }
    }

    private fun choosePage() {
        val choices = pages.pages.map { it.name }.toTypedArray()
        val automatic = CheckBox(this).apply {
            id = R.id.automatic_profiles
            setText(R.string.automatic_profiles)
            isChecked = automaticProfiles
        }
        val dialog = GlassDialog(this).setTitle(R.string.pages)
            .setView(framed(automatic))
            .setSingleChoiceItems(choices, pages.pages.indexOf(displayedPage())) { picker, index ->
                picker.dismiss()
                openPage(pages.pages[index])
            }
            .setPositiveButton(R.string.page_new) { _, _ -> editPage(false) }
        if (displayedPage() == pages.selected && pages.selected != pages.home) {
            dialog.setNeutralButton(R.string.page_rename) { _, _ -> editPage(true) }
            dialog.setNegativeButton(R.string.page_delete) { _, _ ->
                GlassDialog(this).setMessage(getString(R.string.page_confirm, pages.selected.name))
                    .setNegativeButton(android.R.string.cancel, null)
                    .setPositiveButton(R.string.page_delete) { _, _ ->
                        pages.deleteSelected()
                        showUpdatedDeck()
                    }.show()
            }
        }
        val picker = dialog.show()
        automatic.setOnClickListener {
            automaticProfiles = automatic.isChecked
            activeProfile = null
            picker.dismiss()
            show(Screen.DECK)
        }
    }

    private fun framed(input: View) = LinearLayout(this).apply {
        setPadding(dp(20), dp(12), dp(20), dp(8))
        addView(input, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
    }

    private fun editPage(rename: Boolean) {
        val input = EditText(this).apply {
            id = R.id.page_input
            setSingleLine()
            hint = getString(R.string.page_name)
            filters = arrayOf(InputFilter.LengthFilter(DeckPages.MAX_PAGE_NAME))
            if (rename) {
                setText(pages.selected.name)
                selectAll()
            }
        }
        val dialog = GlassDialog(this)
            .setTitle(if (rename) R.string.page_rename else R.string.page_new)
            .setView(framed(input)).setNegativeButton(android.R.string.cancel, null)
            .setPositiveButton(android.R.string.ok, null).show()
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
            val name = input.text.toString()
            val accepted = if (rename) pages.rename(name) else pages.create(name)
            if (accepted) {
                if (!rename) {
                    automaticProfiles = false
                    activeProfile = null
                }
                dialog.dismiss()
                if (screen == Screen.ADD) showChange(null) else showUpdatedDeck()
            } else input.error = getString(R.string.page_invalid)
        }
    }

    override fun onDestroy() {
        unregisterBack?.invoke()
        unregisterBack = null
        super.onDestroy()
    }

    @Deprecated("Legacy Android back navigation")
    @Suppress("DEPRECATION")
    override fun onBackPressed() {
        if (screen == Screen.DECK) super.onBackPressed() else back()
    }

    private fun activatePad(pad: Pad) {
        val previous = counts[pad] ?: 0
        if (previous == Int.MAX_VALUE) return
        counts[pad] = previous + 1
        if (previous == 0) render() else buttons.getValue(pad).showCount(previous + 1)
    }

    private enum class Action { HELLO, IDENTIFY, PREPARE, VERIFY, FORGET, WIFI }

    private fun connectionDialog() {
        val form = layoutInflater.inflate(R.layout.connect_dialog, null)
        val input = form.findViewById<EditText>(android.R.id.edit).apply {
            setText(lastAddress)
            selectAll()
        }
        val dialog = GlassDialog(this)
            .setTitle(R.string.connect_title)
            .setMessage(R.string.connect_info)
            .setView(form)
            .setNegativeButton(android.R.string.cancel, null)
            .setNeutralButton(R.string.once, null)
            .setPositiveButton(R.string.connect, null)
            .show()
        fun submit(continuous: Boolean) {
            val text = input.text.toString()
            val address = WifiTarget.parse(text)
            // An empty address means USB only.
            if (text.isNotEmpty() && address == null) {
                input.error = getString(R.string.wifi_invalid)
                return
            }
            lastAddress = text
            dialog.dismiss()
            if (continuous) {
                choice.wifi = address
                // A screen that came back while the dialog was open may already hold the previous address.
                if (session != null) disconnect()
                connectByItself()
            } else checkConnection(if (address == null) Action.VERIFY else Action.WIFI, address)
        }
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener { submit(true) }
        dialog.getButton(AlertDialog.BUTTON_NEUTRAL).setOnClickListener { submit(false) }
    }

    private fun connectByItself() {
        choice.automatic = true
        startSession()
    }

    private fun startSession() {
        if (session != null || activeProbe != null) return
        lateinit var owner: ReconnectSession
        owner = ReconnectSession(
            plan = ReconnectPlan(choice.wifi, ::onWifi),
            attempt = { probe, route, ready ->
                link.run(probe, (route as? Route.Wifi)?.address, events(owner, ready))
            },
            notify = { state, route ->
                runOnUiThread {
                    if (session !== owner) return@runOnUiThread
                    if (state == ReconnectSession.State.RETRYING) {
                        remote.detach()
                        projects.detach()
                        devMenu.detach()
                        notices.detach()
                        input.detach()
                        parts.forEach(PcPart::detach)
                        updateContextProfile(null)
                    }
                    if (state == ReconnectSession.State.REJECTED || state == ReconnectSession.State.INVALID_REPLY)
                        releaseSession()
                    indicator.session(state, when (route) {
                        Route.Usb -> R.string.usb
                        is Route.Wifi -> R.string.wifi
                        null -> null
                    })
                }
            }
        )
        session = owner
        findViewById<TextView>(R.id.tools_hint).setText(R.string.tools_busy)
        connectionButtons.forEach { it.isEnabled = it === connect }
        connect.setText(R.string.disconnect)
        // Connect is what a new user needs. Disconnect is not.
        connect.glass.energy = .2f
        owner.start()
    }

    /** Every callback is dropped once its session is no longer the one on the screen. */
    private fun events(owner: ReconnectSession, ready: () -> Unit): LinkEvents {
        fun onScreen(update: () -> Unit) = runOnUiThread { if (session === owner) update() }
        return LinkEvents(
            ready = ready,
            actions = { actions -> onScreen { remote.attach(actions) } },
            result = { feedback -> onScreen { remote.complete(feedback) } },
            projects = { requests ->
                onScreen {
                    projects.attach(requests)
                    selectLastProject()
                }
            },
            projectReply = { reply -> onScreen { projects.receive(reply) } },
            gitStatus = { reply -> onScreen { projects.receiveGit(reply) } },
            devQueue = { queue -> onScreen { devMenu.attach(queue) } },
            devReply = { deliver -> onScreen(deliver) },
            notices = { queue -> onScreen { notices.attach(queue) } },
            input = { queue -> onScreen { input.attach(queue) } },
            small = { requests -> onScreen { parts.forEach { it.attach(requests) } } },
            snapshot = { snapshot ->
                onScreen {
                    indicator.snapshot(snapshot)
                    remote.update(snapshot.allowed)
                    updateContextProfile(snapshot.profile)
                }
            },
            includeProfile = { automaticProfiles }
        )
    }

    private fun pairedLink(probe: ProbeConnection, wifi: InetAddress?, events: LinkEvents) {
        val factory = try {
            UsbPairing(noBackupFilesDir).socketFactory()
        } catch (error: java.io.IOException) {
            throw java.security.KeyStoreException("Pairing unavailable", error)
        }
        probe.maintain(wifi, factory, { wifiNetwork().bindSocket(it) }, events.ready,
            onActions = events.actions, onResult = events.result, includeProfile = events.includeProfile,
            onProjectsReady = events.projects, onProjectReply = events.projectReply,
            onGitStatus = events.gitStatus, onDevReady = events.devQueue, onDevReply = events.devReply,
            onNoticesReady = events.notices, onInputReady = events.input,
            onSmallReady = events.small, onSnapshot = events.snapshot)
    }

    private fun selectLastProject() {
        val name = choice.project ?: return
        projects.select(name) { selected -> if (!selected) choice.project = null }
    }

    /** Closes the session and keeps the choice to connect again. */
    private fun disconnect() {
        releaseSession()
        indicator.reset()
    }

    private fun releaseSession() {
        val previous = session
        session = null
        remote.detach()
        projects.detach()
        devMenu.detach()
        notices.release()
        input.detach()
        parts.forEach(PcPart::detach)
        updateContextProfile(null)
        previous?.close()
        findViewById<TextView>(R.id.tools_hint).setText(R.string.tools_hint)
        connect.setText(R.string.connect)
        connect.glass.energy = 1f
        connectionButtons.forEach { it.isEnabled = true }
    }

    private fun wifiNetwork(): android.net.Network {
        val manager = getSystemService(ConnectivityManager::class.java)
        val network = manager.activeNetwork ?: throw WifiUnavailable()
        val caps = manager.getNetworkCapabilities(network) ?: throw WifiUnavailable()
        if (!caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) ||
            !caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)) {
            throw WifiUnavailable()
        }
        return network
    }

    private fun onWifi() = try {
        wifiNetwork()
        true
    } catch (_: WifiUnavailable) {
        false
    }

    private fun pairingDialog() {
        GlassDialog(this)
            .setTitle(R.string.pair)
            .setMessage(R.string.pair_info)
            .setPositiveButton(R.string.prepare) { _, _ -> checkConnection(Action.PREPARE) }
            .setNegativeButton(android.R.string.cancel, null)
            .setNeutralButton(R.string.forget) { _, _ ->
                GlassDialog(this)
                    .setMessage(R.string.confirm_forget)
                    .setPositiveButton(R.string.forget) { _, _ -> checkConnection(Action.FORGET) }
                    .setNegativeButton(android.R.string.cancel, null).show()
            }.show()
    }

    private fun checkConnection(action: Action, address: InetAddress? = null) {
        if (activeProbe != null || session != null) return
        val probe = ProbeConnection()
        activeProbe = probe
        connectionButtons.forEach { it.isEnabled = false }
        val checking = if (action == Action.WIFI) R.string.wifi_checking else R.string.checking
        indicator.check(getString(checking), R.color.ink_soft)
        thread(name = "Connection test") {
            val message = try {
                probe.use { perform(action, it, address) }
            } catch (_: WifiUnavailable) {
                runOnUiThread { finishProbe(probe, getString(R.string.wifi_unavailable), R.color.heat) }
                return@thread
            } catch (_: java.io.IOException) {
                if (action == Action.IDENTIFY) {
                    runOnUiThread { finishProbe(probe, getString(R.string.identity_error), R.color.heat) }
                    return@thread
                }
                null
            } catch (_: Exception) {
                null
            }
            val error = when (action) {
                Action.HELLO -> R.string.failed
                Action.IDENTIFY -> R.string.failed
                Action.VERIFY -> R.string.unverified
                Action.WIFI -> R.string.wifi_failed
                else -> R.string.pairing_error
            }
            runOnUiThread {
                // A verified address is the latest one of the PC.
                if (action == Action.WIFI && message != null && activeProbe === probe) choice.wifi = address
                finishProbe(probe, message ?: getString(error), if (message == null) R.color.heat else R.color.light)
            }
        }
    }

    private class WifiUnavailable : java.io.IOException()

    private fun perform(action: Action, probe: ProbeConnection, address: InetAddress?): String? = when (action) {
        Action.WIFI -> {
            val network = wifiNetwork()
            val tls = UsbPairing(noBackupFilesDir).socketFactory()
            probe.verifyWifi(requireNotNull(address), tls) { network.bindSocket(it) }
                ?.let { getString(R.string.wifi_verified) }
        }
        Action.PREPARE -> {
            UsbPairing(noBackupFilesDir).prepare()
            getString(R.string.prepared)
        }
        Action.FORGET -> {
            UsbPairing(noBackupFilesDir).forget()
            getString(R.string.forgotten)
        }
        Action.VERIFY -> {
            val factory = UsbPairing(noBackupFilesDir).socketFactory()
            probe.exchange(ProbeRequest(), factory)?.let { getString(R.string.paired) }
        }
        Action.HELLO -> probe.exchange(ProbeRequest())?.let { getString(R.string.passed) }
        Action.IDENTIFY -> {
            val id = InstallationIdentity.load(noBackupFilesDir)
            val number = probe.exchange(ProbeRequest(installationId = id))?.deviceNumber
            number?.let { getString(R.string.device_number, it) }
        }
    }

    private fun finishProbe(probe: ProbeConnection, message: String, color: Int) {
        if (activeProbe !== probe) return
        activeProbe = null
        connectionButtons.forEach { it.isEnabled = true }
        indicator.check(message, color)
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus && ::fullscreen.isInitialized) fullscreen.applyMode()
    }

    override fun onStart() {
        super.onStart()
        widgets.start()
        pcStatus.start()
        if (choice.automatic == true) startSession()
    }

    override fun onStop() {
        widgets.stop()
        pcStatus.stop()
        val running = activeProbe
        activeProbe = null
        running?.close()
        disconnect()
        super.onStop()
    }

    private fun render() {
        buttons.forEach { (pad, button) -> button.showCount(counts[pad] ?: 0) }
        progress.progress = counts.size
        label.text = if (counts.size == buttons.size) {
            getString(R.string.complete)
        } else {
            getString(R.string.progress, counts.size, buttons.size)
        }
        findViewById<ShardButton>(R.id.open_touch).detail = label.text
        reset.isEnabled = counts.isNotEmpty()
    }

    override fun onSaveInstanceState(outState: Bundle) {
        counts.forEach { (pad, count) -> outState.putInt(pad.actionId, count) }
        outState.putBoolean(STATE_FULLSCREEN, fullscreen.enabled)
        outState.putString(STATE_UNRESOLVED, remote.unresolvedAction?.id)
        outState.putString(STATE_SCREEN, screen.name)
        outState.putString(STATE_OPENED_FROM, openedFrom.name)
        outState.putBoolean(STATE_AUTOMATIC_PROFILES, automaticProfiles)
        super.onSaveInstanceState(outState)
    }

    private companion object {
        const val STATE_FULLSCREEN = "fullscreen"
        const val STATE_UNRESOLVED = "unresolved_action"
        const val STATE_SCREEN = "screen"
        const val STATE_OPENED_FROM = "opened_from"
        const val STATE_AUTOMATIC_PROFILES = "automatic_profiles"
        const val ADD_TAG = "add_button"
        val VOLUME_KEYS = setOf(RemoteAction.MEDIA_MUTE, RemoteAction.MEDIA_VOLUME_UP, RemoteAction.MEDIA_VOLUME_DOWN)
    }
}
