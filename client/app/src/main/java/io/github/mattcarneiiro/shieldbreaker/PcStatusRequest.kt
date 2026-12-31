package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID

/** Memory is in MB, the disk of Windows in GB and the uptime in seconds. A PC without a battery has no charge. */
internal data class PcLoad(
    val cpu: Int?,
    val memoryUsed: Long,
    val memoryTotal: Long,
    val diskFree: Long,
    val diskTotal: Long,
    val uptime: Long,
    val battery: Int? = null,
    val charging: Boolean = false
)

/** A null load means that the PC could not read itself. */
internal data class PcStatusReply(val load: PcLoad?)

internal class PcStatusRequest(id: UUID = UUID.randomUUID()) : DevRequest<PcStatusReply>("pc_status", id = id) {
    override fun read(status: String, data: Map<String, Any?>?): PcStatusReply? = when (status) {
        "failed" -> if (data == null) PcStatusReply(null) else null
        "ok" -> data?.let(::load)?.let(::PcStatusReply)
        else -> null
    }

    private fun load(data: Map<String, Any?>): PcLoad? {
        fun number(name: String, range: LongRange) = (data[name] as? Long)?.takeIf { it in range }
        val memoryTotal = number("memoryTotal", 1..LARGEST) ?: return null
        val diskTotal = number("diskTotal", 1..LARGEST) ?: return null
        val memoryUsed = number("memoryUsed", 0..memoryTotal) ?: return null
        val diskFree = number("diskFree", 0..diskTotal) ?: return null
        val uptime = number("uptime", 0..LARGEST) ?: return null
        var fields = 5
        var cpu: Int? = null
        if ("cpu" in data) {
            cpu = number("cpu", 0L..100L)?.toInt() ?: return null
            fields++
        }
        var battery: Int? = null
        var charging = false
        if ("battery" in data) {
            battery = number("battery", 0L..100L)?.toInt() ?: return null
            charging = data["charging"] as? Boolean ?: return null
            fields += 2
        }
        // Nothing else, and never a charge without a battery.
        if (data.size != fields) return null
        return PcLoad(cpu, memoryUsed, memoryTotal, diskFree, diskTotal, uptime, battery, charging)
    }

    private companion object {
        // Far above any PC, and small enough to calculate with.
        const val LARGEST = 1L shl 40
    }
}
