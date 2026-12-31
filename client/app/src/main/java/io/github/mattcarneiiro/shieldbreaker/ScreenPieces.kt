package io.github.mattcarneiiro.shieldbreaker

/** A tool of the app that can be a piece of the screen. The permissions are those of the Host list. */
internal enum class ScreenTool(val id: String, val label: Int, val icon: Int, val permissions: List<String>) {
    VOLUME("tool:volume", R.string.volume_title, R.drawable.glyph_volume, listOf("media.level")),
    INPUT("tool:input", R.string.input_title, R.drawable.glyph_mouse, listOf("input.mouse", "input.keyboard")),
    PROGRAMS("tool:programs", R.string.screen_all_programs, R.drawable.glyph_programs, listOf("app.open")),
    CHANGES("tool:changes", R.string.screen_changes, R.drawable.glyph_git, listOf("git.diff")),
    AGENTS("tool:agents", R.string.screen_agents, R.drawable.glyph_agent,
        listOf("agent.read", "agent.prompt", "agent.approve", "agent.cancel")),
    PROJECT("tool:project", R.string.screen_project, R.drawable.glyph_project, emptyList()),
    VSCODE("tool:vscode", R.string.vscode_open, R.drawable.glyph_code, listOf("vscode.open")),
    TESTS("tool:tests", R.string.test_menu, R.drawable.glyph_test, listOf("test.run")),
    BUILDS("tool:builds", R.string.build_menu, R.drawable.glyph_build, listOf("build.run")),
    TASKS("tool:tasks", R.string.task_menu, R.drawable.glyph_run, listOf("task.run")),
    LOGS("tool:logs", R.string.log_title, R.drawable.glyph_log, listOf("log.read")),
    SERVERS("tool:servers", R.string.servers_title, R.drawable.glyph_server, emptyList()),
    DOCKER("tool:docker", R.string.docker_containers, R.drawable.glyph_docker, listOf("docker.read", "docker.control")),
    WSL("tool:wsl", R.string.wsl, R.drawable.glyph_linux, listOf("wsl.read", "wsl.open"));

    /** A tool that works on the selected project asks for one first. */
    val needsProject: Boolean
        get() = this == CHANGES || this == VSCODE || this == TESTS || this == BUILDS || this == TASKS || this == LOGS
}

/** A piece that shows something by itself. */
internal enum class LivePiece(val id: String, val label: Int, val icon: Int, val permissions: List<String>) {
    CLOCK("live:clock", R.string.widget_clock, R.drawable.glyph_clock, emptyList()),
    CONNECTION("live:connection", R.string.widget_connection, R.drawable.glyph_link, emptyList()),
    UPTIME("live:uptime", R.string.widget_uptime, R.drawable.glyph_pc, emptyList()),
    PC("live:pc", R.string.widget_pcload, R.drawable.glyph_status, listOf("pc.status"))
}

/** Something that this app knows how to show. */
internal sealed interface PieceKind {
    val permissions: List<String>

    data class Action(val action: RemoteAction) : PieceKind {
        override val permissions get() = listOf(action.id)
    }

    /** [program] is the ID in the list of programs of the PC. */
    data class Program(val program: String) : PieceKind {
        override val permissions get() = listOf(ScreenPieces.OPEN_PERMISSION)
    }

    data class Tool(val tool: ScreenTool) : PieceKind {
        override val permissions get() = tool.permissions
    }

    data class Live(val piece: LivePiece) : PieceKind {
        override val permissions get() = piece.permissions
    }
}

/**
 * The IDs of the pieces, the same fixed list as in ScreenPieces.cs of the Host. An action is `action:` with its ID, and
 * a program is `program:` with its ID in the list of programs.
 */
internal object ScreenPieces {
    const val ACTION = "action:"
    const val PROGRAM = "program:"

    /** Lets the tablet open the programs on its screen, and no other one. */
    const val OPEN_PERMISSION = "app.screen"

    private val PROGRAM_ID = Regex("[0-9a-f]{16}")

    /** The PC counter is a check of the connection, so it is never a piece. */
    val actions: List<RemoteAction> = RemoteAction.entries.filter { !it.reportsCounter }

    /** Null for a piece that this app doesn't know. It is not shown. */
    fun of(id: String): PieceKind? = when {
        id.startsWith(ACTION) -> actions.firstOrNull { it.id == id.removePrefix(ACTION) }?.let(PieceKind::Action)
        id.startsWith(PROGRAM) -> id.removePrefix(PROGRAM).takeIf(PROGRAM_ID::matches)?.let(PieceKind::Program)
        else -> ScreenTool.entries.firstOrNull { it.id == id }?.let(PieceKind::Tool)
            ?: LivePiece.entries.firstOrNull { it.id == id }?.let(PieceKind::Live)
    }
}
