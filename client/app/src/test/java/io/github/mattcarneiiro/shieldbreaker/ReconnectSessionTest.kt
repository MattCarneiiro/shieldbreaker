package io.github.mattcarneiiro.shieldbreaker

import java.io.IOException
import java.net.ProtocolException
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
            attempt = { socket, ack ->
                sockets.add(socket)
                if (sockets.size == 8) ack()
                throw IOException("Host offline")
            },
            notify = { states.add(it) },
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
            attempt = { _, _ ->
                when (attempts.incrementAndGet()) {
                    1 -> throw SSLHandshakeException("Connection closed by peer")
                    2 -> throw SSLHandshakeException("Handshake failed").apply { initCause(java.io.EOFException()) }
                    else -> { retried.countDown(); throw InterruptedException() }
                }
            },
            notify = {},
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
                attempt = { _, _ -> throw failure },
                notify = { if (it == expected) rejected.countDown() },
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
            attempt = { _, _ -> attempts.incrementAndGet(); throw IOException() },
            notify = {},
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
