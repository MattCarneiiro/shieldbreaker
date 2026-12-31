package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.app.AlertDialog
import android.content.res.Configuration
import android.os.Build
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.view.View
import android.widget.EditText
import java.net.InetAddress
import android.os.Bundle
import android.widget.Button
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
    private enum class Screen { HOME, TOUCH, TOOLS, AGENTS, INPUT, PROGRAMS }
    private var screen = Screen.HOME
    private lateinit var agents: AgentScreen
    internal lateinit var screenView: ScreenView
    internal lateinit var input: InputScreen
    internal lateinit var programs: ProgramsScreen
    /** What asks the PC by itself. Add a part when its screen is built. */
    internal val parts = mutableListOf<PcPart>()
    internal lateinit var volume: VolumeControl
    private lateinit var slots: PcSlots
    /** A screen calls its ask to have the PC allow something. */
    internal lateinit var permissions: PermissionAsk
    // One reading of the PC for the piece that shows its state.
    private val pcStatus = PcStatusReader()
    private var wide = false
    private var palette = DeckTheme.ORIGINAL
    private var unregisterBack: (() -> Unit)? = null

    // A tool that waits for the choice of a project, or for the connection after the tablet was turned.
    private var pendingTool: ScreenTool? = null
    // The tool whose dialog the user opened last.
    private var openedTool: ScreenTool? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        palette = DeckTheme.saved(this)
        DeckTheme.current = palette
        // The plate covers the whole window. A second background below it would be painted in every frame.
        window.setBackgroundDrawable(null)
        wide = resources.configuration.orientation == Configuration.ORIENTATION_LANDSCAPE
        findViewById<View>(R.id.choose_theme).setOnClickListener { chooseTheme() }
        fullscreen = Fullscreen(window, findViewById(R.id.fullscreen),
            savedInstanceState?.getBoolean(STATE_FULLSCREEN, true) ?: true)

        indicator = ConnectionIndicator(findViewById(R.id.connection), findViewById(R.id.check_result))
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
        screenView.restore(savedInstanceState?.getString(STATE_PAGE), savedInstanceState?.getString(STATE_PROFILE))
        indicator.onChange = {
            screenView.status(it)
            showHeader()
        }
        indicator.reset()
        screenView.draw()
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
        pendingTool = ScreenTool.entries.firstOrNull { it.name == savedInstanceState?.getString(STATE_TOOL) }
        val savedScreen = savedInstanceState?.getString(STATE_SCREEN)
        show(Screen.entries.firstOrNull { it.name == savedScreen } ?: Screen.HOME)
        applyTheme(palette)
    }

    private fun openConnection() {
        if (choice.automatic == null) connectionDialog() else connectByItself()
    }

    private fun buildScreens() {
        findViewById<View>(R.id.open_touch).setOnClickListener { show(Screen.TOUCH) }
        findViewById<View>(R.id.open_tools).setOnClickListener { show(if (screen == Screen.TOOLS) Screen.HOME else Screen.TOOLS) }
        findViewById<View>(R.id.back_to_deck).setOnClickListener { back() }
        input = InputScreen(findViewById(R.id.input_screen), remote, wide)
        permissions = PermissionAsk(remote).also(parts::add)
        remote.onAsk = permissions::ask
        devMenu.onAskPc = permissions::ask
        permissions.onAllowed += remote::granted
        permissions.onAllowed += input::granted
        programs = ProgramsScreen(findViewById(R.id.programs_screen), remote, ::openConnection)
        parts.add(programs)
        slots = PcSlots(remote::slotsChanged)
        parts.add(slots)
        remote.slots = slots
        remote.onGrants = slots::ask
        volume = VolumeControl(remote)
        parts += volume
        remote.onExecuted = { if (it in VOLUME_KEYS) volume.changedOnPc() }
        val explain = {
            if (pcStatus.state == PcState.Blocked)
                remote.refused(getString(R.string.pc_blocked), getString(R.string.pc_blocked_allow), PcStatusReader.GRANT,
                    getString(R.string.widget_pcload))
            else remote.offline()
        }
        parts += pcStatus
        permissions.onAllowed += programs::granted
        permissions.onAllowed += volume::granted
        permissions.onAllowed += pcStatus::granted

        val frame = findViewById<ScreenFrame>(R.id.home)
        screenView = ScreenView(frame, remote, volume, slots, ScreenStore(noBackupFilesDir), object : ScreenHost {
            override val paired get() = UsbPairing.paired(noBackupFilesDir)
            override fun connect() = openConnection()
            override fun pair() = pairingDialog()
            override fun open(tool: ScreenTool) = openTool(tool)
            override fun note(tool: ScreenTool) = toolNote(tool)
            override fun explainPc() = explain()
            override fun unblocked(permission: String) = permissions.onAllowed.forEach { it(permission) }
            override fun changed() = piecesChanged()
        })
        frame.onTouched = screenView::touched
        pcStatus.onChange = screenView::load
        permissions.onAllowed += screenView::granted
        parts.add(screenView)

        agents = AgentScreen(findViewById(R.id.agent_screen), devMenu, ::openConnection)
        projects.onChange = {
            screenView.update()
            openPending()
        }
        projects.onCancel = { pendingTool = null }
        notices.onChange = { screenView.update() }
        devMenu.onConnection = {
            screenView.update()
            agents.connection()
            openPending()
        }
    }

    private fun piecesChanged() {
        pcStatus.wanted = screen == Screen.HOME && screenView.has(LivePiece.PC)
        volume.screenChanged()
        glanceProject()
    }

    /** The pieces about the project show what Git says, without a dialog. */
    private fun glanceProject() {
        if (screen == Screen.HOME && (screenView.has(ScreenTool.PROJECT) || screenView.has(ScreenTool.CHANGES)))
            projects.glance()
    }

    private fun toolNote(tool: ScreenTool): Pair<CharSequence?, Boolean> {
        val project = projects.current
        return when {
            tool == ScreenTool.AGENTS -> {
                val notice = notices.pending.lastOrNull()
                if (notice == null) getString(if (devMenu.connected) R.string.agents_quiet else R.string.screen_agents_hint) to false
                else getString(notice.kind.message, notice.agent, notice.project) to (notice.kind == NoticeKind.WAITING)
            }
            tool == ScreenTool.PROJECT -> {
                val branch = projects.git?.branch
                when {
                    project == null -> getString(R.string.screen_project_none) to false
                    branch == null -> project to false
                    else -> getString(R.string.screen_project_line, project, branch) to false
                }
            }
            tool.needsProject -> (project ?: getString(R.string.screen_project_none)) to false
            tool == ScreenTool.PROGRAMS -> getString(R.string.screen_programs_hint) to false
            tool == ScreenTool.INPUT -> getString(R.string.screen_input_hint) to false
            else -> null to false
        }
    }

    private fun openTool(tool: ScreenTool) {
        pendingTool = null
        openedTool = tool
        when {
            tool == ScreenTool.INPUT -> show(Screen.INPUT)
            tool == ScreenTool.PROGRAMS -> show(Screen.PROGRAMS)
            tool == ScreenTool.AGENTS -> {
                val waiting = notices.pending.lastOrNull()?.takeIf { it.kind == NoticeKind.WAITING }
                if (waiting != null) notices.open(waiting) else show(Screen.AGENTS)
            }
            tool == ScreenTool.PROJECT -> projects.choose()
            tool.needsProject && projects.current == null -> {
                pendingTool = tool
                projects.choose()
            }
            tool == ScreenTool.CHANGES ->
                GitChangesScreen(devMenu, requireNotNull(projects.current), projects::showGitStatus).show()
            else -> devMenu.open(devMenu.tool(when (tool) {
                ScreenTool.VSCODE -> R.string.vscode_open
                ScreenTool.TESTS -> R.string.test_menu
                ScreenTool.BUILDS -> R.string.build_menu
                ScreenTool.TASKS -> R.string.task_menu
                ScreenTool.LOGS -> R.string.log_title
                ScreenTool.SERVERS -> R.string.servers_title
                ScreenTool.DOCKER -> R.string.docker_containers
                else -> R.string.wsl
            }))
        }
    }

    private fun openPending() {
        val tool = pendingTool ?: return
        if (!devMenu.connected || tool.needsProject && projects.current == null) return
        pendingTool = null
        // Not from inside the call that reports the change.
        window.decorView.post { if (devMenu.connected) openTool(tool) }
    }

    private fun back() = show(when (screen) {
        Screen.TOUCH -> Screen.TOOLS
        else -> Screen.HOME
    })

    private fun chooseTheme() {
        val options = DeckTheme.entries.map { getString(it.label) }.toTypedArray()
        GlassDialog(this).setTitle(R.string.theme)
            .setSingleChoiceItems(options, palette.ordinal) { dialog, index ->
                dialog.dismiss()
                applyTheme(DeckTheme.entries[index])
                DeckTheme.save(this, palette)
            }.show()
    }

    internal fun updateContextProfile(name: String?) = screenView.follow(name)

    @Suppress("DEPRECATION")
    private fun applyTheme(theme: DeckTheme) {
        palette = theme
        DeckTheme.current = theme
        window.statusBarColor = role(R.color.shell_low)
        window.navigationBarColor = role(R.color.canvas)
        val plate = findViewById<PlateLayout>(R.id.plate)
        plate.applyTheme()
        Look.theme(plate)
        buttons.values.forEach { it.applyTheme() }
        indicator.applyTheme()
        notices.applyTheme()
        remote.applyTheme()
        input.applyTheme()
        programs.applyTheme()
        volume.applyTheme()
        screenView.applyTheme()
    }

    // Navigation stays in one Activity so it never closes or recreates the paired socket.
    private fun show(destination: Screen) {
        val home = destination == Screen.HOME
        if (home) {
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
        val panels = mapOf(Screen.AGENTS to R.id.agent_screen, Screen.TOOLS to R.id.tools,
            Screen.TOUCH to R.id.test_panel, Screen.INPUT to R.id.input_screen, Screen.PROGRAMS to R.id.programs_screen)
        for ((where, id) in panels) findViewById<View>(id).visibility = if (where == screen) View.VISIBLE else View.GONE
        findViewById<View>(R.id.home).visibility = if (home) View.VISIBLE else View.GONE
        findViewById<View>(R.id.panel_scroll).visibility = if (home) View.GONE else View.VISIBLE
        piecesChanged()
        when (screen) {
            Screen.AGENTS -> agents.load()
            Screen.INPUT -> input.opened()
            Screen.PROGRAMS -> programs.opened()
            else -> Unit
        }
        findViewById<TextView>(R.id.deck_title).apply {
            visibility = if (home) View.GONE else View.VISIBLE
            text = when (screen) {
                Screen.HOME -> ""
                Screen.AGENTS -> getString(R.string.screen_agents)
                Screen.TOOLS -> getString(R.string.settings)
                Screen.TOUCH -> getString(R.string.title)
                Screen.INPUT -> getString(R.string.input_short)
                Screen.PROGRAMS -> getString(R.string.programs_title)
            }
        }
        findViewById<View>(R.id.back_to_deck).visibility = if (home) View.GONE else View.VISIBLE
        findViewById<View>(R.id.brand).visibility = if (home) View.VISIBLE else View.GONE
        showHeader()
        if (previous == screen) return
        remote.leave()
        if (previous == Screen.INPUT) leaveInput()
        if (previous == Screen.PROGRAMS) programs.closed()
        findViewById<View>(R.id.panel_scroll).scrollTo(0, 0)
        enter(findViewById(panels[screen] ?: R.id.home))
        when {
            !home -> findViewById<View>(if (previous == Screen.TOUCH) R.id.open_touch else R.id.back_to_deck).requestFocus()
            previous == Screen.TOOLS -> findViewById<View>(R.id.open_tools).requestFocus()
        }
    }

    /** Connect is there while it is needed. Disconnect stays in Settings, out of the way of the screen. */
    private fun showHeader() {
        findViewById<View>(R.id.wifi).visibility =
            if (session == null || screen == Screen.TOOLS) View.VISIBLE else View.GONE
    }

    /** New content is there at once: only its last steps move. */
    private fun enter(view: View) {
        if (!view.isLaidOut || view.visibility != View.VISIBLE) return
        view.animate().cancel()
        // Each piece fades by itself. Otherwise the tablet paints the screen into a buffer first, in every frame.
        view.forceHasOverlappingRendering(false)
        view.alpha = .25f
        view.translationY = view.dp(12).toFloat()
        view.animate().alpha(1f).translationY(0f).setDuration(200).setInterpolator(Motion.out).start()
    }

    /** The keyboard of the tablet belongs to the field that is gone. */
    private fun leaveInput() {
        input.closed()
        val field = input.field
        field.clearFocus()
        getSystemService(android.view.inputmethod.InputMethodManager::class.java)
            .hideSoftInputFromWindow(field.windowToken, 0)
    }

    override fun onDestroy() {
        unregisterBack?.invoke()
        unregisterBack = null
        super.onDestroy()
    }

    @Deprecated("Legacy Android back navigation")
    @Suppress("DEPRECATION")
    override fun onBackPressed() {
        if (screen == Screen.HOME) super.onBackPressed() else back()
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
        showHeader()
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
            includeProfile = { true }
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
        previous?.close()
        findViewById<TextView>(R.id.tools_hint).setText(R.string.tools_hint)
        connect.setText(R.string.connect)
        connect.glass.energy = 1f
        connectionButtons.forEach { it.isEnabled = true }
        showHeader()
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
                // The screen belonged to the PC that is forgotten.
                if (action == Action.FORGET && message != null) screenView.forget()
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
        // Pairing may have changed what the empty screen offers.
        screenView.update()
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus && ::fullscreen.isInitialized) fullscreen.applyMode()
    }

    override fun onStart() {
        super.onStart()
        screenView.start()
        pcStatus.start()
        if (choice.automatic == true) startSession()
    }

    override fun onStop() {
        screenView.stop()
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
        outState.putString(STATE_PAGE, screenView.page)
        outState.putString(STATE_PROFILE, screenView.profile)
        val tool = pendingTool ?: openedTool?.takeIf { devMenu.showing }
        outState.putString(STATE_TOOL, tool?.name)
        super.onSaveInstanceState(outState)
    }

    private companion object {
        const val STATE_FULLSCREEN = "fullscreen"
        const val STATE_UNRESOLVED = "unresolved_action"
        const val STATE_SCREEN = "screen"
        const val STATE_PAGE = "page"
        const val STATE_PROFILE = "profile"
        const val STATE_TOOL = "tool"
        val VOLUME_KEYS = setOf(RemoteAction.MEDIA_MUTE, RemoteAction.MEDIA_VOLUME_UP, RemoteAction.MEDIA_VOLUME_DOWN)
    }
}
