package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID

private const val LIST_REPLY_BYTES = 16 * 1024
private const val MOST_PROGRAMS = 2000
private const val MOST_IN_A_PAGE = 200
private val SHORT_ID = Regex("[0-9a-f]{16}")

/** A program of the Start menu of the PC. The id says nothing about where it is. */
internal data class PcProgram(val id: String, val name: String) {
    companion object {
        fun validId(id: String) = SHORT_ID.matches(id)
        fun validName(name: String) = name.length in 1..64 && name.none(Char::isISOControl)
    }
}

internal enum class ProgramListStatus(val wire: String) {
    OK("ok"),
    /** The PC still reads its Start menu. */
    LOADING("loading"),
    FAILED("failed")
}

/** One page of the list. Version changes when the list of the PC does. */
internal data class ProgramPage(val status: ProgramListStatus, val version: String = "", val total: Int = 0,
                                val programs: List<PcProgram> = emptyList())

internal class ProgramsListRequest(private val from: Int = 0, id: UUID = UUID.randomUUID()) :
    DevRequest<ProgramPage>("programs_list", mapOf("from" to "$from"), LIST_REPLY_BYTES, id) {

    override fun read(status: String, data: Map<String, Any?>?): ProgramPage? {
        val code = ProgramListStatus.entries.find { it.wire == status } ?: return null
        if (code != ProgramListStatus.OK) return if (data == null) ProgramPage(code) else null
        if (data?.keys != setOf("version", "total", "from", "programs") || data["from"] != from.toLong()) return null
        val version = (data["version"] as? String)?.takeIf(PcProgram::validId) ?: return null
        val total = (data["total"] as? Long)?.takeIf { it in 0..MOST_PROGRAMS }?.toInt() ?: return null
        val items = data["programs"] as? List<*> ?: return null
        // A page before the end has something in it, or the tablet would ask for ever.
        if (items.size > MOST_IN_A_PAGE || (if (from < total) items.size !in 1..total - from else items.isNotEmpty())) return null
        val programs = items.map { program(it) ?: return null }
        if (programs.distinctBy { it.id }.size != programs.size) return null
        return ProgramPage(code, version, total, programs)
    }

    private fun program(value: Any?): PcProgram? {
        val item = value as? Map<*, *> ?: return null
        if (item.keys != setOf("id", "name")) return null
        val id = (item["id"] as? String)?.takeIf(PcProgram::validId) ?: return null
        val name = (item["name"] as? String)?.takeIf(PcProgram::validName) ?: return null
        return PcProgram(id, name)
    }
}

internal enum class ProgramOpenStatus(val wire: String) {
    OPENED("opened"),
    /** The PC has no program with this id in its list now. */
    UNKNOWN("unknown"),
    FAILED("failed"),
    LOCKED("locked")
}

/** Starts one program of the list. Never send it again by itself. */
internal class ProgramOpenRequest(programId: String, id: UUID = UUID.randomUUID()) :
    DevRequest<ProgramOpenStatus>("programs_open", mapOf("id" to programId), id = id) {

    override fun read(status: String, data: Map<String, Any?>?): ProgramOpenStatus? =
        if (data != null) null else ProgramOpenStatus.entries.find { it.wire == status }
}
