package io.github.mattcarneiiro.shieldbreaker

import java.net.InetAddress

/** What one live connection reports to the screen. The connection worker calls all of them. */
internal class LinkEvents(
    /** The PC acknowledged the session. */
    val ready: () -> Unit,
    val actions: (RemoteActions) -> Unit,
    val result: (ActionFeedback) -> Unit,
    val projects: (ProjectRequests) -> Unit,
    val projectReply: (ProjectReply) -> Unit,
    val gitStatus: (GitStatusReply) -> Unit,
    val devQueue: (DevQueue) -> Unit,
    val devReply: (() -> Unit) -> Unit,
    val notices: (DevQueue) -> Unit,
    val input: (InputQueue) -> Unit,
    val small: (SmallRequests) -> Unit,
    val snapshot: (HostSnapshot) -> Unit,
    val includeProfile: () -> Boolean
)

/** One paired connection, from start to loss. Tests replace it, so they open no socket. */
internal fun interface PcLink {
    /** Returns or throws when the connection ends. A null address is the USB tunnel. */
    fun run(probe: ProbeConnection, wifi: InetAddress?, events: LinkEvents)
}
