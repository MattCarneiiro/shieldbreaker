package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID

/** The slots that the PC owner filled. A slot that the owner does not allow yet has no name. */
internal class SlotsRequest(id: UUID = UUID.randomUUID()) :
    DevRequest<Map<RemoteAction, String?>>("slots_list", maxReplyBytes = MAX_REPLY_BYTES, id = id) {

    override fun read(status: String, data: Map<String, Any?>?): Map<RemoteAction, String?>? {
        if (status != "ok" || data?.keys != setOf("slots")) return null
        val list = data["slots"] as? List<*> ?: return null
        val slots = linkedMapOf<RemoteAction, String?>()
        for (item in list) {
            val entry = item as? Map<*, *> ?: return null
            val action = RemoteAction.entries.find { it.isSlot && it.id == entry["id"] } ?: return null
            val name = entry["name"] as? String
            // A second field is the name, and nothing else is allowed.
            if (action in slots || entry.size != if (name == null) 1 else 2) return null
            if (name != null && !isName(name)) return null
            slots[action] = name
        }
        return slots
    }

    private fun isName(name: String) =
        name.length <= LONGEST_NAME && name.isNotBlank() && name.none { it.isISOControl() }

    companion object {
        const val LONGEST_NAME = 40
        const val MAX_REPLY_BYTES = 4096
    }
}

/**
 * What is in the slots of the PC, as long as the tablet is connected. A name can be private, so it stays in memory and
 * never goes to the disk by itself.
 */
internal class PcSlots(private val onChange: () -> Unit) : PcPart {
    private var requests: SmallRequests? = null
    private var slots: Map<RemoteAction, String?>? = null

    override fun attach(requests: SmallRequests) {
        this.requests = requests
        ask()
    }

    override fun detach() {
        requests = null
        show(null)
    }

    /** A name comes only with its grant, so the tablet asks again when the grants change. */
    fun ask() {
        val queue = requests ?: return
        queue.submit("slots", SlotsRequest()) { reply ->
            if (queue === requests && reply is DevOutcome.Reply) show(reply.value)
        }
    }

    fun name(action: RemoteAction): String? = slots?.get(action)

    /** True only when the PC said that nothing is in the slot. */
    fun missing(action: RemoteAction) = action.isSlot && slots?.containsKey(action) == false

    private fun show(next: Map<RemoteAction, String?>?) {
        if (next == slots) return
        slots = next
        onChange()
    }
}

/** The line that says where the owner fills the slots of a group, or null for a group without slots. */
internal fun whereToFill(group: ActionGroup): Int? = when (group) {
    ActionGroup.TARGETS, ActionGroup.SCRIPTS -> R.string.slots_none_files
    ActionGroup.MACROS -> R.string.slots_none_macros
    else -> null
}
