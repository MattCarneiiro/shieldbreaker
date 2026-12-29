package io.github.mattcarneiiro.shieldbreaker

import java.io.IOException
import java.net.InetAddress
import java.net.ProtocolException
import java.util.Collections
import java.util.UUID
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import javax.net.ssl.SSLHandshakeException
import javax.net.ssl.SSLPeerUnverifiedException
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ReconnectSessionTest {
    @Test
    fun backoffCapsAndResetsOnlyAfterAcknowledgement() {
        val delays = mutableListOf<Long>()
        val sockets = mutableSetOf<ProbeConnection>()
        val states = mutableListOf<ReconnectSession.State>()
        val done = CountDownLatch(1)
        val session = ReconnectSession(
            plan = ReconnectPlan(),
            attempt = { socket, _, ack ->
                sockets.add(socket)
                if (sockets.size == 8) ack()
                throw IOException("Host offline")
            },
            notify = { state, _ -> states.add(state) },
            pause = {
                delays.add(it)
                if (delays.size == 8) {
                    done.countDown()
                    throw InterruptedException()
                }
            }
        )
        session.use {
            it.start()
            assertTrue(done.await(2, TimeUnit.SECONDS))
        }
        assertEquals(listOf(1000L, 2000L, 4000L, 8000L, 16000L, 30000L, 30000L, 1000L), delays)
        assertEquals(8, sockets.size)
        assertEquals(1, states.count { it == ReconnectSession.State.CONNECTED })
        assertEquals(8, states.count { it == ReconnectSession.State.RETRYING })
    }

    @Test
    fun retriesWhenTheUsbForwarderClosesDuringHandshake() {
        val retried = CountDownLatch(1)
        val attempts = AtomicInteger()
        ReconnectSession(
            plan = ReconnectPlan(),
            attempt = { _, _, _ ->
                when (attempts.incrementAndGet()) {
                    1 -> throw SSLHandshakeException("Connection closed by peer")
                    2 -> throw SSLHandshakeException("Handshake failed").apply { initCause(java.io.EOFException()) }
                    else -> { retried.countDown(); throw InterruptedException() }
                }
            },
            notify = { _, _ -> },
            pause = {}
        ).use {
            it.start()
            assertTrue(retried.await(2, TimeUnit.SECONDS))
        }
        assertEquals(3, attempts.get())
    }

    @Test
    fun neverRetriesRejectedCredentialsOrWrongAcknowledgements() {
        for (failure in listOf(SSLHandshakeException("pin"), SSLPeerUnverifiedException("peer"),
            SSLHandshakeException("Connection closed by peer").apply {
                initCause(java.security.cert.CertificateException("mismatch"))
            },
            javax.net.ssl.SSLProtocolException("fatal alert"),
            ProtocolException("wrong id"), java.security.KeyStoreException("missing"))) {
            val rejected = CountDownLatch(1)
            val retries = AtomicInteger()
            val expected = if (failure is ProtocolException) ReconnectSession.State.INVALID_REPLY
                else ReconnectSession.State.REJECTED
            ReconnectSession(
                plan = ReconnectPlan(),
                attempt = { _, _, _ -> throw failure },
                notify = { state, _ -> if (state == expected) rejected.countDown() },
                pause = { retries.incrementAndGet() }
            ).use {
                it.start()
                assertTrue(rejected.await(2, TimeUnit.SECONDS))
            }
            assertEquals(0, retries.get())
        }
    }

    @Test
    fun disconnectInterruptsBackoffAndPreventsAnotherAttempt() {
        val entered = CountDownLatch(1)
        val interrupted = CountDownLatch(1)
        val attempts = AtomicInteger()
        val session = ReconnectSession(
            plan = ReconnectPlan(),
            attempt = { _, _, _ -> attempts.incrementAndGet(); throw IOException() },
            notify = { _, _ -> },
            pause = {
                entered.countDown()
                try { Thread.sleep(30_000) } finally { interrupted.countDown() }
            }
        )
        session.use {
            it.start()
            assertTrue(entered.await(2, TimeUnit.SECONDS))
        }
        assertTrue(interrupted.await(1, TimeUnit.SECONDS))
        assertEquals(1, attempts.get())
    }

    @Test
    fun aFailedUsbAttemptGoesToWifiWithoutWaiting() {
        // Without a mapping the connection is refused. With one and no Host it opens and closes.
        for (failure in listOf(java.net.ConnectException("refused"),
            SSLHandshakeException("Connection closed by peer"))) {
            val events = Collections.synchronizedList(mutableListOf<String>())
            val connected = CountDownLatch(1)
            ReconnectSession(
                plan = ReconnectPlan(wifi) { true },
                attempt = { _, route, ack ->
                    events.add(name(route))
                    if (route == Route.Usb) throw failure
                    ack()
                    Thread.sleep(30_000)
                },
                notify = { state, route ->
                    if (state == ReconnectSession.State.CONNECTED) {
                        events.add("connected " + name(route))
                        connected.countDown()
                    }
                },
                pause = { events.add("wait") }
            ).use {
                it.start()
                assertTrue(connected.await(2, TimeUnit.SECONDS))
            }
            assertEquals(listOf("usb", "wifi", "connected wifi"), events)
        }
    }

    @Test
    fun aSessionKeepsItsTransportUntilItEndsAndThenStartsOverWithUsb() {
        val events = Collections.synchronizedList(mutableListOf<String>())
        val attempts = AtomicInteger()
        val done = CountDownLatch(1)
        ReconnectSession(
            plan = ReconnectPlan(wifi) { true },
            attempt = { _, route, ack ->
                events.add(name(route))
                when (attempts.incrementAndGet()) {
                    1 -> { ack(); throw IOException("cable unplugged") }
                    2 -> throw IOException("no cable")
                    3 -> { ack(); throw IOException("Wi-Fi lost") }
                    else -> { done.countDown(); throw InterruptedException() }
                }
            },
            notify = { _, _ -> },
            pause = { events.add("wait $it") }
        ).use {
            it.start()
            assertTrue(done.await(2, TimeUnit.SECONDS))
        }
        // A session that worked resets the delay and its round stops there.
        assertEquals(listOf("usb", "wait 1000", "usb", "wifi", "wait 1000", "usb"), events)
    }

    @Test
    fun startingBeforeThePcRetriesBothTransportsAtMostThirtySecondsApart() {
        val events = Collections.synchronizedList(mutableListOf<String>())
        val delays = Collections.synchronizedList(mutableListOf<Long>())
        val connected = CountDownLatch(1)
        ReconnectSession(
            plan = ReconnectPlan(wifi) { true },
            attempt = { _, route, ack ->
                events.add(name(route))
                if (delays.size < 7 || route == Route.Usb) throw IOException("PC off")
                ack()
                Thread.sleep(30_000)
            },
            notify = { state, _ -> if (state == ReconnectSession.State.CONNECTED) connected.countDown() },
            pause = { delays.add(it) }
        ).use {
            it.start()
            assertTrue(connected.await(2, TimeUnit.SECONDS))
        }
        assertEquals(listOf(1000L, 2000L, 4000L, 8000L, 16000L, 30000L, 30000L), delays)
        assertEquals(List(8) { listOf("usb", "wifi") }.flatten(), events)
    }

    @Test
    fun aPairingErrorOnOneTransportStopsAll() {
        val events = Collections.synchronizedList(mutableListOf<String>())
        val rejected = CountDownLatch(1)
        val retries = AtomicInteger()
        val session = ReconnectSession(
            plan = ReconnectPlan(wifi) { true },
            attempt = { _, route, _ ->
                events.add(name(route))
                if (route == Route.Usb) throw IOException("no cable")
                throw SSLPeerUnverifiedException("another pairing")
            },
            notify = { state, route ->
                if (state == ReconnectSession.State.REJECTED) {
                    events.add("rejected " + name(route))
                    rejected.countDown()
                }
            },
            pause = { retries.incrementAndGet() }
        )
        session.use {
            it.start()
            assertTrue(rejected.await(2, TimeUnit.SECONDS))
        }
        assertEquals(listOf("usb", "wifi", "rejected wifi"), events)
        assertEquals(0, retries.get())
    }

    private val wifi = InetAddress.getByAddress(byteArrayOf(192.toByte(), 168.toByte(), 1, 10))

    private fun name(route: Route?) = when (route) {
        Route.Usb -> "usb"
        is Route.Wifi -> "wifi"
        null -> "none"
    }

    @Test
    fun requiresMatchingHeartbeatAndFreshRequestIds() {
        val id = UUID.fromString("e18c4aa5-b577-4e78-9fb7-3b68516a60b6")
        val request = ProbeRequest(id, heartbeat = true)
        fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
        val ack = fixture("heartbeat_ack").toByteArray()
        assertEquals(fixture("heartbeat").filterNot { it.isWhitespace() }, request.encode().decodeToString())
        assertEquals(ProbeReply(), request.decode(ack))
        assertNull(request.decode(fixture("hello_ack").toByteArray()))
        assertNull(ProbeRequest(id).decode(ack))
        val next = ProbeRequest(heartbeat = true)
        assertFalse(request.encode().contentEquals(next.encode()))
        assertNull(next.decode(ack))
    }
}
