package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.res.ColorStateList
import android.os.Build
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.view.View
import android.view.ViewGroup
import android.widget.RadioGroup
import android.widget.EditText
import android.widget.ImageButton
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
    private lateinit var indicator: ConnectionIndicator
    private lateinit var remote: RemotePanel
    private lateinit var projects: ProjectPicker
    private lateinit var devMenu: DevMenu
    private lateinit var notices: AgentNotices
    private lateinit var fullscreen: Fullscreen
    private lateinit var connectionButtons: List<Button>
    private var activeProbe: ProbeConnection? = null
    private var session: ReconnectSession? = null
    private lateinit var connect: Button
    private var lastAddress = ""
    private lateinit var choice: ConnectionChoice
    internal var link = PcLink { probe, wifi, events -> pairedLink(probe, wifi, events) }
    private enum class Screen { DECK, TOUCH, TOOLS }
    private var screen = Screen.DECK
    private lateinit var pages: DeckPages
    // The connection worker reads the opt-in before each state request.
    @Volatile private var automaticProfiles = false
    private var activeProfile: String? = null
    private lateinit var layoutStore: DeckLayoutStore
    private val layoutTransfer = LayoutTransfer(this, { DeckLayoutFile.Content(pages, palette) }, ::replaceLayout)
    private lateinit var widgets: WidgetPanel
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
        findViewById<Button>(R.id.choose_theme).setOnClickListener { chooseTheme() }
        findViewById<Button>(R.id.pages).setOnClickListener { choosePage() }
        findViewById<Button>(R.id.layout_file).setOnClickListener { layoutTransfer.choose() }
        fullscreen = Fullscreen(window, findViewById(R.id.fullscreen),
            savedInstanceState?.getBoolean(STATE_FULLSCREEN, true) ?: true)

        widgets = WidgetPanel(findViewById(R.id.widget_controls), onRemove = ::confirmRemoveWidget)
        indicator = ConnectionIndicator(findViewById(R.id.connection), findViewById(R.id.check_result))
        indicator.onChange = widgets::update
        indicator.reset()
        findViewById<LauncherTile>(R.id.open_touch).setOnClickListener { show(Screen.TOUCH) }
        findViewById<LauncherTile>(R.id.open_tools).apply {
            describe(getString(R.string.tools_caption))
            setOnClickListener { show(Screen.TOOLS) }
        }
        findViewById<Button>(R.id.back_to_deck).setOnClickListener { show(Screen.DECK) }
        val unresolved = savedInstanceState?.getString(STATE_UNRESOLVED)
        remote = RemotePanel(this, RemoteAction.entries.firstOrNull { it.id == unresolved })
        choice = ConnectionChoice(this)
        lastAddress = choice.wifi?.hostAddress.orEmpty()
        projects = ProjectPicker(findViewById(R.id.projects))
        projects.onRemember = { choice.project = it }
        devMenu = DevMenu(findViewById(R.id.dev_menu), DevMenu.TOOLS, projects)
        projects.onViewChanges = { GitChangesScreen(devMenu, it, projects::showGitStatus).show() }
        notices = AgentNotices(this, devMenu)
        connectionButtons = listOf(R.id.test_usb, R.id.identify, R.id.pair, R.id.pc_address, R.id.verify, R.id.wifi)
            .map { findViewById(it) }
        connect = findViewById(R.id.wifi)
        connect.setOnClickListener {
            when {
                session != null -> {
                    choice.automatic = false
                    disconnect()
                }
                choice.automatic == null -> connectionDialog()
                else -> connectByItself()
            }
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
        val savedScreen = savedInstanceState?.getString(STATE_SCREEN)
        show(Screen.entries.firstOrNull { it.name == savedScreen } ?: Screen.DECK)
        applyTheme(palette)
    }

    private fun chooseTheme() {
        val options = DeckTheme.entries.map { getString(it.label) }.toTypedArray()
        AlertDialog.Builder(this).setTitle(R.string.theme)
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
        fun color(role: Int) = theme.color(this, role)
        fun tint(role: Int) = ColorStateList.valueOf(color(role))
        val canvas = color(R.color.canvas)
        findViewById<View>(R.id.panel_scroll).setBackgroundColor(canvas)
        window.statusBarColor = canvas
        window.navigationBarColor = canvas
        for (id in listOf(R.id.header_separator, R.id.header_divider)) {
            findViewById<View>(id).setBackgroundColor(color(R.color.divider))
        }
        for ((role, ids) in listOf(
            R.color.primary to listOf(R.id.app_title, R.id.deck_title, R.id.touch_title,
                R.id.progress_label, R.id.usb_tools_title, R.id.test_usb, R.id.identify, R.id.pair, R.id.pc_address),
            R.color.secondary to listOf(R.id.empty_page, R.id.touch_instructions, R.id.tools_hint),
            R.color.lime to listOf(R.id.pages, R.id.choose_theme, R.id.layout_file, R.id.back_to_deck, R.id.reset, R.id.projects, R.id.dev_menu),
            R.color.canvas to listOf(R.id.wifi, R.id.verify)
        )) {
            ids.forEach { findViewById<TextView>(it).setTextColor(color(role)) }
        }
        val iconTint = if (theme == DeckTheme.ORIGINAL) null else tint(R.color.lime)
        findViewById<ImageButton>(R.id.fullscreen).imageTintList = iconTint
        for (id in listOf(R.id.reset, R.id.back_to_deck)) {
            findViewById<TextView>(id).compoundDrawableTintList = iconTint
        }
        val checkButtons = listOf(R.id.test_usb, R.id.identify, R.id.pair, R.id.pc_address)
        // Keep dark lettering on the light divider-colored diagnostics in High contrast.
        for (id in checkButtons) {
            findViewById<Button>(id).apply {
                backgroundTintList = tint(R.color.divider)
                if (theme == DeckTheme.HIGH_CONTRAST) setTextColor(canvas)
            }
        }
        for (id in listOf(R.id.wifi, R.id.verify)) {
            findViewById<View>(id).backgroundTintList = tint(R.color.lime)
        }
        progress.progressTintList = tint(R.color.lime)
        progress.progressBackgroundTintList = tint(R.color.divider)
        for (id in listOf(R.id.open_touch, R.id.open_tools)) {
            findViewById<LauncherTile>(id).applyTheme(theme)
        }
        buttons.values.forEach { it.applyTheme(theme) }
        indicator.applyTheme(theme)
        notices.applyTheme(theme)
        // Custom buttons first: their lock marks copy the new label color.
        applyCustomButtonTheme(findViewById(R.id.custom_controls))
        remote.applyTheme(theme)
        widgets.applyTheme(theme)
    }

    private fun applyCustomButtonTheme(group: ViewGroup) {
        for (index in 0 until group.childCount) {
            when (val child = group.getChildAt(index)) {
                is Button -> palette.button(child)
                is ViewGroup -> applyCustomButtonTheme(child)
            }
        }
    }

    // Navigation stays in one Activity so it never closes or recreates the paired socket.
    private fun show(destination: Screen) {
        val onDeck = destination == Screen.DECK
        if (onDeck) {
            unregisterBack?.invoke()
            unregisterBack = null
        } else if (Build.VERSION.SDK_INT >= 33 && unregisterBack == null) {
            val callback = android.window.OnBackInvokedCallback { show(Screen.DECK) }
            onBackInvokedDispatcher.registerOnBackInvokedCallback(
                android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT, callback)
            unregisterBack = { onBackInvokedDispatcher.unregisterOnBackInvokedCallback(callback) }
        }
        val previous = screen
        screen = destination
        val page = displayedPage()
        val editable = page == pages.selected
        val home = page == pages.home
        findViewById<View>(R.id.deck).visibility = if (onDeck && home) View.VISIBLE else View.GONE
        val custom = onDeck && !home
        val empty = pages.buttonsOn(page).isEmpty() && pages.widgetsOn(page).isEmpty()
        findViewById<View>(R.id.empty_page).visibility = if (custom && empty) View.VISIBLE else View.GONE
        widgets.render(if (custom) pages.widgetsOn(page) else emptyList(), editable)
        findViewById<View>(R.id.feedback_container).visibility = if (onDeck) View.VISIBLE else View.GONE
        renderCustomButtons(page.takeIf { custom }, editable)
        for (id in listOf(R.id.pages, R.id.layout_file)) {
            findViewById<View>(id).visibility = if (onDeck) View.VISIBLE else View.GONE
        }
        findViewById<TextView>(R.id.deck_title).apply {
            text = page.name
            visibility = if (onDeck) View.VISIBLE else View.GONE
        }
        findViewById<View>(R.id.back_to_deck).visibility = if (onDeck) View.GONE else View.VISIBLE
        findViewById<View>(R.id.test_panel).visibility = if (screen == Screen.TOUCH) View.VISIBLE else View.GONE
        findViewById<View>(R.id.tools).visibility = if (screen == Screen.TOOLS) View.VISIBLE else View.GONE
        findViewById<View>(R.id.panel_scroll).scrollTo(0, 0)
        if (previous != screen) {
            val focus = when {
                !onDeck -> R.id.back_to_deck
                previous == Screen.TOUCH -> R.id.open_touch
                else -> R.id.open_tools
            }
            findViewById<View>(focus).requestFocus()
        }
    }

    private fun renderCustomButtons(page: DeckPage?, editable: Boolean) {
        val panel = findViewById<LinearLayout>(R.id.custom_controls)
        panel.removeAllViews()
        panel.visibility = if (page != null) View.VISIBLE else View.GONE
        val controls = mutableListOf<Pair<View, RemoteAction>>()
        if (page != null) {
            for ((index, config) in pages.buttonsOn(page).withIndex()) {
                val row = LinearLayout(this)
                val run = Button(this).apply {
                    text = config.name
                    isAllCaps = false
                    maxLines = 1
                    ellipsize = android.text.TextUtils.TruncateAt.END
                }
                row.addView(run, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
                controls.add(run to config.action)
                if (editable) row.addView(Button(this).apply {
                    tag = editTag(index)
                    setText(R.string.edit_button)
                    contentDescription = getString(R.string.edit_named_button, config.name)
                    setOnClickListener { editButton(index) }
                })
                panel.addView(row)
            }
            if (editable) panel.addView(Button(this).apply {
                tag = ADD_TAG
                setText(R.string.add_button)
                setOnClickListener { editButton(null) }
            })
            if (editable && pages.availableWidgets.isNotEmpty()) panel.addView(Button(this).apply {
                tag = ADD_WIDGET_TAG
                setText(R.string.add_widget)
                setOnClickListener { addWidget() }
            })
        }
        applyCustomButtonTheme(panel)
        remote.bindCustom(controls)
    }

    // Rebuilding the rows drops focus, so D-pad users land back on the control they worked with.
    private fun focusCustom(index: Int?, tag: String = ADD_TAG) {
        val panel = findViewById<LinearLayout>(R.id.custom_controls)
        (panel.findViewWithTag<View>(index?.let(::editTag)) ?: panel.findViewWithTag(tag)
            ?: panel.findViewWithTag(ADD_TAG))?.requestFocus()
    }

    private fun addWidget() {
        val choices = pages.availableWidgets
        AlertDialog.Builder(this).setTitle(R.string.add_widget)
            .setItems(choices.map { getString(WidgetPanel.title(it)) }.toTypedArray()) { _, index ->
                pages.addWidget(choices[index])
                showUpdatedDeck()
                focusCustom(null, ADD_WIDGET_TAG)
            }
            .setNegativeButton(android.R.string.cancel, null).show()
    }

    private fun confirmRemoveWidget(widget: DeckWidget) {
        AlertDialog.Builder(this)
            .setMessage(getString(R.string.remove_widget_confirm, getString(WidgetPanel.title(widget))))
            .setNegativeButton(android.R.string.cancel, null)
            .setPositiveButton(R.string.remove_button) { _, _ ->
                pages.removeWidget(widget)
                showUpdatedDeck()
                focusCustom(null, ADD_WIDGET_TAG)
            }.show()
    }

    private fun editTag(index: Int) = "edit_$index"

    private fun editButton(index: Int?) {
        val config = index?.let { pages.buttons[it] }
        val name = EditText(this).apply {
            id = R.id.button_input
            setSingleLine()
            filters = arrayOf(InputFilter.LengthFilter(DeckPages.MAX_BUTTON_NAME))
            hint = getString(R.string.button_name)
            setText(config?.name)
        }
        val choices = RadioGroup(this)
        for (action in RemoteAction.entries) {
            val option = RadioButton(this).apply {
                id = View.generateViewId()
                tag = action
                setText(action.optionLabel)
            }
            choices.addView(option)
            if (action == (config?.action ?: RemoteAction.INCREMENT)) choices.check(option.id)
        }
        val form = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            addView(name)
            addView(choices)
        }
        val builder = AlertDialog.Builder(this)
            .setTitle(if (config == null) getString(R.string.add_button) else getString(R.string.edit_named_button, config.name))
            .setView(ScrollView(this).apply { addView(form) }).setNegativeButton(android.R.string.cancel, null)
            .setPositiveButton(android.R.string.ok, null)
        if (index != null && config != null) builder.setNeutralButton(R.string.remove_button) { _, _ ->
            AlertDialog.Builder(this).setMessage(getString(R.string.remove_named_button, config.name))
                .setNegativeButton(android.R.string.cancel, null)
                .setPositiveButton(R.string.remove_button) { _, _ ->
                    pages.removeButton(index)
                    showUpdatedDeck()
                    focusCustom(null)
                }.show()
        }
        val dialog = builder.show()
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
            val action = choices.findViewById<RadioButton>(choices.checkedRadioButtonId).tag as RemoteAction
            if (pages.saveButton(index, name.text.toString(), action)) {
                dialog.dismiss()
                showUpdatedDeck()
                focusCustom(index)
            } else name.error = getString(R.string.button_invalid, DeckPages.MAX_BUTTON_NAME)
        }
    }

    private fun choosePage() {
        val choices = pages.pages.map { it.name }.toTypedArray()
        val automatic = CheckBox(this).apply {
            id = R.id.automatic_profiles
            setText(R.string.automatic_profiles)
            isChecked = automaticProfiles
            setPaddingRelative((20 * resources.displayMetrics.density).toInt(), 0, 0, 0)
        }
        val dialog = AlertDialog.Builder(this).setTitle(R.string.pages)
            .setView(automatic)
            .setSingleChoiceItems(choices, pages.pages.indexOf(displayedPage())) { picker, index ->
                automaticProfiles = false
                activeProfile = null
                pages.select(pages.pages[index])
                picker.dismiss()
                showUpdatedDeck()
            }
            .setPositiveButton(R.string.page_new) { _, _ -> editPage(false) }
        if (displayedPage() == pages.selected && pages.selected != pages.home) {
            dialog.setNeutralButton(R.string.page_rename) { _, _ -> editPage(true) }
            dialog.setNegativeButton(R.string.page_delete) { _, _ ->
                AlertDialog.Builder(this).setMessage(getString(R.string.page_confirm, pages.selected.name))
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
        val dialog = AlertDialog.Builder(this)
            .setTitle(if (rename) R.string.page_rename else R.string.page_new)
            .setView(input).setNegativeButton(android.R.string.cancel, null)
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
                showUpdatedDeck()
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
        if (screen == Screen.DECK) super.onBackPressed() else show(Screen.DECK)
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
        val dialog = AlertDialog.Builder(this)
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
            onNoticesReady = events.notices, onSnapshot = events.snapshot)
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
        updateContextProfile(null)
        previous?.close()
        findViewById<TextView>(R.id.tools_hint).setText(R.string.tools_hint)
        connect.setText(R.string.connect)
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
        AlertDialog.Builder(this)
            .setTitle(R.string.pair)
            .setMessage(R.string.pair_info)
            .setPositiveButton(R.string.prepare) { _, _ -> checkConnection(Action.PREPARE) }
            .setNegativeButton(android.R.string.cancel, null)
            .setNeutralButton(R.string.forget) { _, _ ->
                AlertDialog.Builder(this)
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
        indicator.check(getString(checking), R.color.secondary)
        thread(name = "Connection test") {
            val message = try {
                probe.use { perform(action, it, address) }
            } catch (_: WifiUnavailable) {
                runOnUiThread { finishProbe(probe, getString(R.string.wifi_unavailable), R.color.amber) }
                return@thread
            } catch (_: java.io.IOException) {
                if (action == Action.IDENTIFY) {
                    runOnUiThread { finishProbe(probe, getString(R.string.identity_error), R.color.amber) }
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
                finishProbe(probe, message ?: getString(error), if (message == null) R.color.amber else R.color.lime)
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
        if (choice.automatic == true) startSession()
    }

    override fun onStop() {
        widgets.stop()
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
        findViewById<LauncherTile>(R.id.open_touch).describe(label.text.toString())
        reset.isEnabled = counts.isNotEmpty()
        reset.alpha = if (reset.isEnabled) 1f else 0.5f
    }

    override fun onSaveInstanceState(outState: Bundle) {
        counts.forEach { (pad, count) -> outState.putInt(pad.actionId, count) }
        outState.putBoolean(STATE_FULLSCREEN, fullscreen.enabled)
        outState.putString(STATE_UNRESOLVED, remote.unresolvedAction?.id)
        outState.putString(STATE_SCREEN, screen.name)
        outState.putBoolean(STATE_AUTOMATIC_PROFILES, automaticProfiles)
        super.onSaveInstanceState(outState)
    }

    private companion object {
        const val STATE_FULLSCREEN = "fullscreen"
        const val STATE_UNRESOLVED = "unresolved_action"
        const val STATE_SCREEN = "screen"
        const val STATE_AUTOMATIC_PROFILES = "automatic_profiles"
        const val ADD_TAG = "add_button"
        const val ADD_WIDGET_TAG = "add_widget"
    }
}
