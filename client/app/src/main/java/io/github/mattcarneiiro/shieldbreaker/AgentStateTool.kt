package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.content.Context
import java.util.UUID

internal enum class AgentRunState(val wire: String) {
    STARTING("starting"), IDLE("idle"), WORKING("working"), WAITING("waiting"), ENDED("ended");

    /** A turn is running or about to run. */
    val busy get() = this == STARTING || this == WORKING || this == WAITING
}

internal enum class AgentTurnResult(val wire: String, val label: Int) {
    COMPLETED("completed", R.string.agent_turn_completed),
    INTERRUPTED("interrupted", R.string.agent_turn_interrupted),
    FAILED("failed", R.string.agent_turn_failed)
}

/** Seconds belong to the current turn, or to the latest one while the agent is idle. */
internal data class AgentSessionState(
    val id: Long,
    val state: AgentRunState,
    val lastTurn: AgentTurnResult?,
    val seconds: Long
)

/** Reads the session object that agent replies share. Returns null for anything outside the contract. */
internal fun readSessionState(value: Any?): AgentSessionState? {
    val map = value as? Map<*, *> ?: return null
    if (map.keys != setOf("id", "state", "lastTurn", "seconds")) return null
    val turn = map["lastTurn"]?.let { wire -> AgentTurnResult.entries.find { it.wire == wire } ?: return null }
    return AgentSessionState(
        (map["id"] as? Long)?.takeIf { it > 0 } ?: return null,
        AgentRunState.entries.find { it.wire == map["state"] } ?: return null,
        turn,
        (map["seconds"] as? Long)?.takeIf { it >= 0 } ?: return null
    )
}

/** The state in words, with the duration of a running turn or the result of the latest one. */
internal fun AgentSessionState.describe(context: Context): String {
    val time = if (seconds < 60) context.getString(R.string.task_seconds, seconds)
        else context.getString(R.string.task_minutes, seconds / 60, seconds % 60)
    fun withTurn(text: Int) = listOfNotNull(context.getString(text), lastTurn?.let { context.getString(it.label) })
        .joinToString(" ")
    return when (state) {
        AgentRunState.STARTING -> context.getString(R.string.agent_state_starting)
        AgentRunState.WORKING -> context.getString(R.string.agent_state_working, time)
        AgentRunState.WAITING -> context.getString(R.string.agent_state_waiting)
        AgentRunState.IDLE -> withTurn(R.string.agent_state_ready)
        AgentRunState.ENDED -> withTurn(R.string.agent_state_ended)
    }
}

internal sealed interface AgentStateReply {
    data object NoProject : AgentStateReply
    data object NotFound : AgentStateReply
    /** A null session means that the agent has none in this project. */
    data class State(val project: String, val session: AgentSessionState?) : AgentStateReply
}

internal class AgentStateRequest(private val agent: String, id: UUID = UUID.randomUUID()) :
    DevRequest<AgentStateReply>("agent_state", mapOf("agent" to agent), id = id) {

    override fun read(status: String, data: Map<String, Any?>?): AgentStateReply? = when (status) {
        "no_project" -> if (data == null) AgentStateReply.NoProject else null
        "not_found" -> if (data == null) AgentStateReply.NotFound else null
        "ok" -> data?.let(::state)
        else -> null
    }

    private fun state(data: Map<String, Any?>): AgentStateReply? {
        if (data.keys != setOf("project", "agent", "session") || data["agent"] != agent) return null
        val project = (data["project"] as? String)?.takeIf(::validProjectName) ?: return null
        val session = data["session"]?.let { readSessionState(it) ?: return null }
        return AgentStateReply.State(project, session)
    }
}

/** Opens the screen of the agent's session in the selected project, or offers a new one. */
internal object CurrentSessionOption : AgentOption {
    override val label = R.string.agent_current_session

    override fun open(menu: DevMenu, project: String, agent: AgentInfo) {
        menu.submit(AgentStateRequest(agent.name)) { reply ->
            when (reply) {
                is AgentStateReply.State -> reply.session
                    ?.let { AgentSessionDialog(menu, reply.project, agent.name, it.id).show() }
                    ?: offerNew(menu, reply.project, agent)
                AgentStateReply.NoProject -> tell(menu, project, agent, R.string.task_no_project)
                AgentStateReply.NotFound -> tell(menu, project, agent, R.string.agent_prompt_not_found)
            }
        }
    }

    private fun offerNew(menu: DevMenu, project: String, agent: AgentInfo) {
        menu.show(dialog(menu, project, agent, R.string.agent_no_session)
            .setPositiveButton(R.string.agent_new_session) { _, _ -> NewSessionOption.open(menu, project, agent) }
            .setNegativeButton(android.R.string.cancel, null))
    }

    private fun tell(menu: DevMenu, project: String, agent: AgentInfo, message: Int) {
        menu.show(dialog(menu, project, agent, message).setPositiveButton(android.R.string.ok, null))
    }

    private fun dialog(menu: DevMenu, project: String, agent: AgentInfo, message: Int) =
        AlertDialog.Builder(menu.context)
            .setTitle(menu.context.getString(R.string.agent_title, agent.name, project))
            .setMessage(message)
}
