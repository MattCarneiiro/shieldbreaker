package io.github.mattcarneiiro.shieldbreaker

import java.net.ProtocolException

internal enum class Transport(val wireName: String) { USB("usb"), WIFI("wifi") }

/** [allowed] holds the granted actions this client knows, or null when the Host did not report grants. */
internal data class HostSnapshot(val transport: Transport, val uptimeSeconds: Long,
                                 val allowed: Set<RemoteAction>? = null, val profile: String? = null)

/** One instance per authenticated socket. A restarted Host can start again at zero. */
internal class HostStateSync(private val transport: Transport, private val includeProfile: () -> Boolean = { false }) {
    private var previous: Long? = null

    fun refresh(exchange: (ProbeRequest) -> ProbeReply?): HostSnapshot {
        val snapshot = exchange(ProbeRequest(stateFor = transport, includeActions = true,
            includeProfile = includeProfile()))?.snapshot
            ?: throw ProtocolException("Invalid Host state")
        if (snapshot.transport != transport || snapshot.uptimeSeconds < (previous ?: 0L)) {
            throw ProtocolException("Inconsistent Host state")
        }
        previous = snapshot.uptimeSeconds
        return snapshot
    }
}
