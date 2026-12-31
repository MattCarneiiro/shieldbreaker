package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Handler
import android.widget.Button

/** One entry of the Developer menu. Open runs on the main thread after the user picks the entry. */
internal interface DevTool {
    val label: Int
    fun open(menu: DevMenu)
}

/** Main-thread owner of the Developer menu, its single pending request and its open dialog. */
internal class DevMenu(private val button: Button, private val tools: List<DevTool>,
                       /** For tools that lead to another project. */
                       val projects: ProjectSelector? = null) {
    val context = button.context!!
    private var queue: DevQueue? = null
    private var pending: DevCall<*>? = null
    private var dialog: AlertDialog? = null
    private var sessionScreen: Pair<AlertDialog, Long>? = null

    private val tiles = mutableListOf<Pair<ShardButton, DevTool>>()
    // A tap on a tile while another question is on its way. It opens right after it.
    private var wanted: DevTool? = null

    /** Asks the PC for the grant of a request that it blocked. */
    var onAskPc: ((String, CharSequence) -> Unit)? = null

    /** Called when the connection for the tools comes or goes. */
    var onConnection: () -> Unit = {}

    /** Called for a session that the user opened or ended, so that its notice can go. */
    var onSessionSeen: (Long) -> Unit = {}

    /** The agent session whose screen is open. */
    val openSession: Long? get() = sessionScreen?.takeIf { it.first.isShowing }?.second

    val connected: Boolean get() = queue != null

    /** True while a dialog of a tool is open. */
    val showing: Boolean get() = dialog?.isShowing == true

    /** True while a connection is open and no request is waiting. */
    val ready: Boolean get() = queue != null && pending == null

    init {
        button.setOnClickListener { choose() }
        detach()
    }

    fun tool(label: Int): DevTool = (tools + TOOLS).first { it.label == label }

    /** Opens one tool from a tile of its own. */
    fun bind(tile: ShardButton, tool: DevTool) {
        tiles += tile to tool
        tile.isEnabled = connected
        tile.setOnClickListener { open(tool) }
    }

    fun open(tool: DevTool) {
        if (ready) tool.open(this) else if (connected) wanted = tool
        updateButton()
    }

    fun attach(queue: DevQueue) {
        pending = null
        this.queue = queue
        updateButton()
        onConnection()
    }

    fun detach() {
        dialog?.dismiss()
        dialog = null
        queue = null
        pending = null
        wanted = null
        updateButton()
        onConnection()
    }

    /** Sends one request. Returns false when disconnected or busy. A blocked reply is explained here. */
    fun <T : Any> submit(request: DevRequest<T>, onReply: (T) -> Unit) = submit(request, null, onReply)

    /** The same for a caller with its own way to show a blocked reply. */
    fun <T : Any> submit(request: DevRequest<T>, onBlocked: (() -> Unit)?, onReply: (T) -> Unit): Boolean {
        val target = queue ?: return false
        if (pending != null) return false
        lateinit var call: DevCall<T>
        call = DevCall(request) { outcome ->
            // A reply that was posted before a disconnect must not reopen a dialog.
            if (pending === call) {
                pending = null
                updateButton()
                when (outcome) {
                    DevOutcome.Blocked -> if (onBlocked != null) onBlocked() else explainBlocked(request.type)
                    is DevOutcome.Reply -> onReply(outcome.value)
                }
                val tool = wanted
                if (tool != null && ready) {
                    wanted = null
                    tool.open(this)
                }
            }
        }
        if (!target.submit(call)) return false
        pending = call
        updateButton()
        return true
    }

    /** Sends as soon as no other request is waiting, as long as the dialog is open. */
    fun <T : Any> submitFor(dialog: AlertDialog, handler: Handler, request: DevRequest<T>, onReply: (T) -> Unit) {
        if (!dialog.isShowing) return
        val sent = submit(request) { if (dialog.isShowing) onReply(it) }
        if (!sent) handler.postDelayed({ submitFor(dialog, handler, request, onReply) }, RETRY_MILLIS)
    }

    fun sessionOpened(screen: AlertDialog, session: Long) {
        sessionScreen = screen to session
        onSessionSeen(session)
    }

    /** Shows a dialog that closes when the connection ends. It replaces the previous one. */
    fun show(builder: AlertDialog.Builder): AlertDialog {
        dialog?.dismiss()
        val shown = builder.show()
        // A tap must not pass through a window of another app to a button that acts on the PC.
        shown.window!!.decorView.filterTouchesWhenObscured = true
        return shown.also { dialog = it }
    }

    private fun explainBlocked(type: String) {
        val message = GlassDialog(context).setTitle(R.string.dev_menu_title).setMessage(R.string.dev_blocked)
            .setPositiveButton(android.R.string.ok, null)
        onAskPc?.let { ask ->
            message.setNeutralButton(R.string.ask_pc) { _, _ -> ask(type, context.getString(askName(type))) }
        }
        show(message)
    }

    /** How the bar calls what the PC blocks for this request. */
    private fun askName(type: String) = when (type) {
        "vscode_open" -> R.string.ask_name_vscode
        "docker_list" -> R.string.ask_name_docker
        "docker_control" -> R.string.ask_name_docker_control
        "tasks_run" -> R.string.ask_name_tasks
        "tests_run" -> R.string.ask_name_tests
        "builds_run" -> R.string.ask_name_builds
        "logs_read" -> R.string.ask_name_logs
        "wsl_list" -> R.string.ask_name_wsl
        "wsl_open" -> R.string.ask_name_wsl_open
        "git_changes", "git_change" -> R.string.ask_name_git
        "agent_prompt", "agent_resume" -> R.string.ask_name_agent_prompt
        "agent_answer" -> R.string.ask_name_agent_approve
        "agent_cancel", "agent_close" -> R.string.ask_name_agent_cancel
        else -> if (type.startsWith("agent")) R.string.ask_name_agents else R.string.ask_name_tool
    }

    private fun choose() {
        val menu = GlassDialog(context).setTitle(R.string.dev_menu_title)
        if (tools.isEmpty()) menu.setMessage(R.string.dev_menu_empty)
        else menu.setItems(tools.map { context.getString(it.label) }.toTypedArray()) { _, index -> tools[index].open(this) }
        show(menu.setNegativeButton(android.R.string.cancel, null))
    }

    private fun updateButton() {
        button.isEnabled = ready
        button.setText(if (pending == null) R.string.dev_menu else R.string.dev_menu_wait)
        tiles.forEach { (tile, _) -> tile.isEnabled = connected }
    }

    companion object {
        private const val RETRY_MILLIS = 250L

        /** Add one tool per line, in roadmap order. */
        val TOOLS: List<DevTool> = listOf(
            VsCodeTool,
            DockerTool,
            TaskTool(TaskKind.TASK),
            TaskTool(TaskKind.TEST),
            TaskTool(TaskKind.BUILD),
            LogTool,
            WslTool,
            ServerTool,
            AgentTool(AgentTool.OPTIONS),
            AgentSessionsTool,
        )
    }
}
