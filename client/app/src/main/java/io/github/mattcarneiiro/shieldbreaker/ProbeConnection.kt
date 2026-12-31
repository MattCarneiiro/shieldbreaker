package io.github.mattcarneiiro.shieldbreaker

import java.io.Closeable
import java.io.IOException
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.nio.ByteBuffer
import java.net.SocketTimeoutException
import java.net.ProtocolException
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLSocket
import javax.net.ssl.SSLSocketFactory

/** One connection per attempt. Only the loopback path permits plaintext. */
internal class ProbeConnection(private val port: Int = 38471) : Closeable {
    private val socket = Socket()

    fun exchange(request: ProbeRequest, tls: SSLSocketFactory? = null): ProbeReply? =
        send(request, InetSocketAddress("127.0.0.1", port), tls)

    fun verifyWifi(host: InetAddress, tls: SSLSocketFactory, bind: (Socket) -> Unit): ProbeReply? {
        require(WifiTarget.parse(host.hostAddress.orEmpty()) != null)
        bind(socket)
        return send(ProbeRequest(), InetSocketAddress(host, 38472), tls)
    }

    private fun send(request: ProbeRequest, target: InetSocketAddress, tls: SSLSocketFactory?): ProbeReply? =
        try {
            connect(target, tls).use { it.roundTrip(request) }
        } catch (_: IOException) {
            null
        }

    fun maintain(host: InetAddress?, tls: SSLSocketFactory, bindWifi: (Socket) -> Unit,
                 ready: () -> Unit, onActions: (RemoteActions) -> Unit,
                 onResult: (ActionFeedback) -> Unit, includeProfile: () -> Boolean = { false },
                 onProjectsReady: (ProjectRequests) -> Unit = {},
                 onProjectReply: (ProjectReply) -> Unit = {},
                 onGitStatus: (GitStatusReply) -> Unit = {},
                 onDevReady: (DevQueue) -> Unit = {},
                 onDevReply: (() -> Unit) -> Unit = {},
                 onNoticesReady: (DevQueue) -> Unit = {},
                 onInputReady: (InputQueue) -> Unit = {},
                 onSmallReady: (SmallRequests) -> Unit = {},
                 onSnapshot: (HostSnapshot) -> Unit) {
        val target = if (host == null) {
            InetSocketAddress("127.0.0.1", port)
        } else {
            require(WifiTarget.parse(host.hostAddress.orEmpty()) != null)
            bindWifi(socket)
            InetSocketAddress(host, 38472)
        }
        connect(target, tls).use { stream ->
            if (stream.roundTrip(ProbeRequest(heartbeat = true)) == null)
                throw ProtocolException("Unexpected heartbeat response")
            val sync = HostStateSync(if (host == null) Transport.USB else Transport.WIFI, includeProfile)
            val projects = ProjectRequests()
            val dev = DevQueue()
            // Questions for notices run in the background, so they never occupy the user's one request.
            val notices = DevQueue()
            RemoteActions().use { actions ->
                val first = sync.refresh { stream.roundTrip(it) }
                ready()
                onActions(actions)
                onProjectsReady(projects)
                onDevReady(dev)
                onNoticesReady(notices)
                val input = InputQueue(actions.wake)
                onInputReady(input)
                val small = SmallRequests(actions.wake)
                onSmallReady(small)
                onSnapshot(first)
                while (!socket.isClosed) {
                    val nextRefresh = System.nanoTime() + TimeUnit.SECONDS.toNanos(5)
                    while (!socket.isClosed) {
                        projects.take()?.let { command ->
                            if (command == ProjectCommand.GitStatus) {
                                val request = GitStatusRequest()
                                val reply = stream.roundTrip(request.encode())?.let(request::decode)
                                    ?: throw ProtocolException("Invalid Git status acknowledgement")
                                onGitStatus(reply)
                            } else {
                                val request = ProjectRequest(command)
                                val reply = stream.roundTrip(request.encode())?.let(request::decode)
                                    ?: throw ProtocolException("Invalid project acknowledgement")
                                onProjectReply(reply)
                            }
                        }
                        // The user's request goes first. A question for notices waits for the next round.
                        (dev.take() ?: notices.take())?.let { call ->
                            val deliver = stream.roundTrip(call.encode(), call.maxReplyBytes)?.let(call::decode)
                                ?: throw ProtocolException("Invalid developer acknowledgement")
                            onDevReply(deliver)
                        }
                        // One step of the mouse or the keyboard in each round, so that nothing else waits for them.
                        input.take()?.let { call ->
                            val deliver = stream.roundTrip(call.encode())?.let(call::decode)
                                ?: throw ProtocolException("Invalid input acknowledgement")
                            onDevReply(deliver)
                        }
                        small.take()?.let { call ->
                            val deliver = stream.roundTrip(call.encode(), call.maxReplyBytes)?.let(call::decode)
                                ?: throw ProtocolException("Invalid acknowledgement")
                            onDevReply(deliver)
                        }
                        val wait = nextRefresh - System.nanoTime()
                        if (wait <= 0) break
                        // Short waits let a queued project or developer request start without the next refresh.
                        val pause = if (input.isEmpty && small.isEmpty) minOf(wait, QUEUE_POLL_NANOS) else 0
                        actions.processNext(pause) { stream.roundTrip(it) }?.let(onResult)
                    }
                    if (!socket.isClosed) onSnapshot(sync.refresh { stream.roundTrip(it) })
                }
            }
        }
    }

    private fun connect(target: InetSocketAddress, tls: SSLSocketFactory?): Socket {
        socket.connect(target, if (target.address.isLoopbackAddress) 1500 else 3000)
        // The user waits for each small message, so none is held back to be joined with others.
        socket.tcpNoDelay = true
        if (tls == null) {
            require(target.address.isLoopbackAddress)
            return socket
        }
        val secure = tls.createSocket(socket, target.address.hostAddress, target.port, true) as SSLSocket
        secure.enabledProtocols = arrayOf("TLSv1.2")
        secure.soTimeout = 6000
        secure.startHandshake()
        return secure
    }

    private fun Socket.roundTrip(request: ProbeRequest): ProbeReply? =
        roundTrip(request.encode())?.let(request::decode)

    private fun Socket.roundTrip(body: ByteArray, maxReplyBytes: Int = ProbeRequest.MAX_BYTES): ByteArray? {
        val frame = ByteBuffer.allocate(4 + body.size).putInt(body.size).put(body).array()
        getOutputStream().write(frame)
        val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(3)
        val size = ByteBuffer.wrap(readExactly(4, deadline)).int
        if (size !in 1..maxReplyBytes) return null
        return readExactly(size, deadline)
    }

    private fun Socket.readExactly(size: Int, deadline: Long): ByteArray {
        val buffer = ByteArray(size)
        val input = getInputStream()
        var offset = 0
        while (offset < size) {
            val remaining = TimeUnit.NANOSECONDS.toMillis(deadline - System.nanoTime())
            if (remaining <= 0) throw SocketTimeoutException()
            soTimeout = remaining.toInt()
            val read = input.read(buffer, offset, size - offset)
            if (read < 0) throw java.io.EOFException()
            offset += read
        }
        return buffer
    }

    override fun close() = socket.close()

    private companion object {
        val QUEUE_POLL_NANOS = TimeUnit.MILLISECONDS.toNanos(200)
    }
}
