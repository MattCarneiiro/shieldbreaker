package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import java.util.UUID

internal enum class AgentKind(val wire: String, val label: Int) {
    CODEX("codex", R.string.agent_kind_codex), CLAUDE_CODE("claude_code", R.string.agent_kind_claude_code)
}

/** An agent that the PC owner configured. It is not available when the Host can't start its program. */
internal data class AgentInfo(val name: String, val kind: AgentKind, val available: Boolean)

/** A null project means that no project is selected on this socket. */
internal data class AgentListReply(val project: String?, val agents: List<AgentInfo> = emptyList())

internal class AgentListRequest(id: UUID = UUID.randomUUID()) : DevRequest<AgentListReply>("agents_list", id = id) {

    override fun read(status: String, data: Map<String, Any?>?): AgentListReply? {
        if (status == "no_project") return if (data == null) AgentListReply(null) else null
        if (status != "ok" || data == null || data.keys != setOf("project", "agents")) return null
        val project = (data["project"] as? String)?.takeIf(::validProjectName) ?: return null
        val items = data["agents"] as? List<*> ?: return null
        if (items.size > MAX_AGENTS) return null
        val agents = items.map { agent(it) ?: return null }
        return if (agents.distinctBy { it.name }.size == agents.size) AgentListReply(project, agents) else null
    }

    private fun agent(value: Any?): AgentInfo? {
        val map = value as? Map<*, *> ?: return null
        if (map.keys != setOf("name", "kind", "available")) return null
        return AgentInfo(
            (map["name"] as? String)?.takeIf(::validProjectName) ?: return null,
            AgentKind.entries.find { it.wire == map["kind"] } ?: return null,
            map["available"] as? Boolean ?: return null
        )
    }

    private companion object {
        const val MAX_AGENTS = 4
    }
}

/** Something the user can do with an available agent in the selected project. */
internal interface AgentOption {
    val label: Int
    fun open(menu: DevMenu, project: String, agent: AgentInfo)
}

/** Developer menu entry that lists the configured agents and what each one offers. */
internal class AgentTool(private val options: List<AgentOption>) : DevTool {
    override val label = R.string.agent_menu

    override fun open(menu: DevMenu) {
        menu.submit(AgentListRequest()) { showAgents(menu, it) }
    }

    private fun showAgents(menu: DevMenu, reply: AgentListReply) {
        val project = reply.project ?: return tell(menu, text(menu, R.string.agent_menu), R.string.task_no_project)
        val list = AlertDialog.Builder(menu.context)
            .setTitle(menu.context.getString(R.string.agent_list_title, project))
            .setNegativeButton(android.R.string.cancel, null)
        if (reply.agents.isEmpty()) list.setMessage(R.string.agent_empty)
        else list.setItems(reply.agents.map { describe(menu, it) }.toTypedArray()) { _, index ->
            showOptions(menu, project, reply.agents[index])
        }
        menu.show(list)
    }

    private fun showOptions(menu: DevMenu, project: String, agent: AgentInfo) {
        val title = menu.context.getString(R.string.agent_title, agent.name, project)
        if (!agent.available) return tell(menu, title, R.string.agent_unavailable)
        if (options.isEmpty()) return tell(menu, title, R.string.agent_no_options)
        menu.show(AlertDialog.Builder(menu.context).setTitle(title)
            .setItems(options.map { text(menu, it.label) }.toTypedArray()) { _, index ->
                options[index].open(menu, project, agent)
            }
            .setNegativeButton(android.R.string.cancel, null))
    }

    private fun describe(menu: DevMenu, agent: AgentInfo) = menu.context.getString(
        if (agent.available) R.string.agent_entry else R.string.agent_entry_unavailable,
        agent.name, text(menu, agent.kind.label))

    private fun text(menu: DevMenu, id: Int) = menu.context.getString(id)

    private fun tell(menu: DevMenu, title: String, message: Int) {
        menu.show(AlertDialog.Builder(menu.context).setTitle(title).setMessage(message)
            .setPositiveButton(android.R.string.ok, null))
    }

    companion object {
        /** Add one option per line. */
        val OPTIONS: List<AgentOption> = listOf(
            ResumeOption,
            CurrentSessionOption,
            NewSessionOption,
        )
    }
}
