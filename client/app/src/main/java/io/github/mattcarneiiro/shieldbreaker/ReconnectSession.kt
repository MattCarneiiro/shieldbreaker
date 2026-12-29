package io.github.mattcarneiiro.shieldbreaker

import java.io.Closeable
import java.io.EOFException
import java.io.IOException
import java.net.ProtocolException
import java.net.SocketException
import java.net.SocketTimeoutException
import java.security.cert.CertificateException
import javax.net.ssl.SSLHandshakeException
import javax.net.ssl.SSLPeerUnverifiedException
import javax.net.ssl.SSLProtocolException

/** One foreground owner, one worker and at most one live socket. */
internal class ReconnectSession(
    private val plan: ReconnectPlan,
    private val attempt: (ProbeConnection, Route, () -> Unit) -> Unit,
    /** The route is null while no transport is in use. */
    private val notify: (State, Route?) -> Unit,
    private val pause: (Long) -> Unit = { Thread.sleep(it) }
) : Closeable {
    enum class State { CONNECTING, CONNECTED, RETRYING, REJECTED, INVALID_REPLY }
    private val worker = Thread(::run, "Paired connection")
    @Volatile private var stopped = false
    @Volatile private var active: ProbeConnection? = null

    fun start() = worker.start()

    private fun run() {
        var current: Route? = null
        try {
            notify(State.CONNECTING, null)
            while (!stopped) {
                for (route in plan.round()) {
                    current = route
                    var worked = false
                    val connection = ProbeConnection()
                    active = connection
                    try {
                        connection.use {
                            if (stopped) return
                            attempt(it, route) {
                                worked = true
                                plan.connected()
                                if (!stopped) notify(State.CONNECTED, route)
                            }
                        }
                    } catch (error: IOException) {
                        if (error is SSLPeerUnverifiedException || error is ProtocolException) throw error
                        if ((error is SSLHandshakeException || error is SSLProtocolException) &&
                            !interruptedTransport(error)) throw error
                        // A lost network, closed socket or read timeout can recover.
                    } finally {
                        active = null
                    }
                    if (stopped) return
                    // A session that worked is over. The transport is chosen again in a new round.
                    if (worked) break
                }
                notify(State.RETRYING, null)
                pause(plan.nextPause())
            }
        } catch (_: InterruptedException) {
            Thread.currentThread().interrupt()
        } catch (_: ProtocolException) {
            if (!stopped) notify(State.INVALID_REPLY, current)
        } catch (_: Exception) {
            // The pairing key is the same for every transport, so one rejection stops all of them.
            if (!stopped) notify(State.REJECTED, current)
        }
    }

    // An ADB reverse socket can accept TCP while the Host is down. API 24 can
    // then report the transport closing as a handshake failure.
    private fun interruptedTransport(error: IOException): Boolean {
        val causes = generateSequence<Throwable>(error) { it.cause }.take(8).toList()
        if (causes.any { it is CertificateException || it is SSLPeerUnverifiedException }) return false
        return causes.any {
            val message = it.message.orEmpty()
            it is EOFException || it is SocketTimeoutException ||
                ((it is SocketException || it is javax.net.ssl.SSLException) &&
                    (message == "Connection closed by peer" || message == "Connection reset" ||
                        message.endsWith("Connection reset by peer") || message.endsWith("Broken pipe")))
        }
    }

    override fun close() {
        stopped = true
        worker.interrupt()
        active?.close()
    }
}
