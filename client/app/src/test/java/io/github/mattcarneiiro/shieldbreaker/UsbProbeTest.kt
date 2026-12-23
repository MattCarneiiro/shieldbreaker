package io.github.mattcarneiiro.shieldbreaker

import java.io.DataInputStream
import java.net.InetAddress
import java.net.ServerSocket
import java.util.concurrent.FutureTask
import java.util.concurrent.TimeUnit
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class UsbProbeTest {
    private fun exchange(reply: (ByteArray) -> ByteArray): Boolean {
        ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { server ->
            server.soTimeout = 4000
            val probe = UsbProbe(server.localPort)
            val task = FutureTask { probe.check() }
            Thread(task).start()
            server.accept().use { peer ->
                peer.soTimeout = 4000
                val frame = ByteArray(20)
                DataInputStream(peer.getInputStream()).readFully(frame)
                assertEquals("SBP?", String(frame, 0, 4, Charsets.US_ASCII))
                val bytes = reply(frame)
                peer.getOutputStream().write(bytes, 0, 4)
                peer.getOutputStream().write(bytes, 4, bytes.size - 4)
            }
            return task.get(5, TimeUnit.SECONDS)
        }
    }

    @Test
    fun acceptsOnlyTheResponseForThisProbe() {
        assertTrue(exchange { it.apply { this[3] = '!'.code.toByte() } })
    }

    @Test
    fun rejectsEcho() {
        assertFalse(exchange { it })
    }

    @Test
    fun rejectsWrongId() {
        assertFalse(exchange {
            it[3] = '!'.code.toByte()
            it[4] = it[4].inc()
            it
        })
    }

    @Test
    fun rejectsTruncatedResponse() {
        assertFalse(exchange {
            it[3] = '!'.code.toByte()
            it.copyOf(19)
        })
    }
}
