package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID

private const val MAX_DISTRIBUTIONS = 16
private const val LIST_REPLY_BYTES = 2048

internal data class WslDistribution(val name: String, val version: Int, val running: Boolean, val isDefault: Boolean)

internal enum class WslListStatus(val wire: String) {
    OK("ok"), UNAVAILABLE("wsl_unavailable"), FAILED("failed")
}

internal data class WslList(val status: WslListStatus, val distributions: List<WslDistribution> = emptyList(),
                            val truncated: Boolean = false)

internal enum class WslOpenStatus(val wire: String) {
    OPENED("opened"), NOT_FOUND("not_found"), UNAVAILABLE("wsl_unavailable"), FAILED("failed")
}

/** Project is the workspace the terminal opens in, or null for the Linux home folder. */
internal data class WslOpened(val status: WslOpenStatus, val project: String? = null)

internal fun validDistributionName(name: String) =
    name.length in 1..64 && name.first() != '-' && name.none(Char::isISOControl)

internal class WslListRequest(id: UUID = UUID.randomUUID()) :
    DevRequest<WslList>("wsl_list", maxReplyBytes = LIST_REPLY_BYTES, id = id) {

    override fun read(status: String, data: Map<String, Any?>?): WslList? {
        val code = WslListStatus.entries.find { it.wire == status } ?: return null
        if (code != WslListStatus.OK) return if (data == null) WslList(code) else null
        if (data?.keys != setOf("distributions", "truncated")) return null
        val truncated = data["truncated"] as? Boolean ?: return null
        val items = data["distributions"] as? List<*> ?: return null
        if (items.size > MAX_DISTRIBUTIONS) return null
        val distributions = items.map { distribution(it) ?: return null }
        if (distributions.count { it.isDefault } > 1 ||
            distributions.distinctBy { it.name }.size != distributions.size) return null
        return WslList(code, distributions, truncated)
    }

    private fun distribution(value: Any?): WslDistribution? {
        val item = value as? Map<*, *> ?: return null
        if (item.keys != setOf("name", "version", "running", "default")) return null
        val name = (item["name"] as? String)?.takeIf(::validDistributionName) ?: return null
        val version = (item["version"] as? Long)?.takeIf { it == 1L || it == 2L } ?: return null
        return WslDistribution(name, version.toInt(), item["running"] as? Boolean ?: return null,
            item["default"] as? Boolean ?: return null)
    }
}

/** Opens a terminal on the PC, which starts the distribution. Send only after the user confirms. */
internal class WslOpenRequest(private val distribution: String, id: UUID = UUID.randomUUID()) :
    DevRequest<WslOpened>("wsl_open", mapOf("distribution" to distribution), id = id) {

    override fun read(status: String, data: Map<String, Any?>?): WslOpened? {
        val code = WslOpenStatus.entries.find { it.wire == status } ?: return null
        if (code != WslOpenStatus.OPENED) return if (data == null) WslOpened(code) else null
        if (data?.keys != setOf("distribution", "project") || data["distribution"] != distribution) return null
        val project = data["project"]?.let { (it as? String)?.takeIf(::validProjectName) ?: return null }
        return WslOpened(code, project)
    }
}
