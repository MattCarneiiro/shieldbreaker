package io.github.mattcarneiiro.shieldbreaker

import java.io.Closeable
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Socket
import java.nio.ByteBuffer
import java.util.UUID
import java.util.concurrent.TimeUnit

/** One short diagnostic exchange over an existing adb reverse mapping. */
internal class UsbProbe(private val port: Int = 38471) : Closeable {
    private val socket = Socket()

    fun check(): Boolean {
        val id = UUID.randomUUID()
        val frame = ByteBuffer.allocate(20)
            .put("SBP?".toByteArray(Charsets.US_ASCII))
            .putLong(id.mostSignificantBits)
            .putLong(id.leastSignificantBits)
            .array()

        return try {
            socket.use {
                it.connect(InetSocketAddress("127.0.0.1", port), 1500)
                it.getOutputStream().write(frame)
                val reply = ByteArray(frame.size)
                val input = it.getInputStream()
                val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(3)
                var offset = 0
                while (offset < reply.size) {
                    val remaining = TimeUnit.NANOSECONDS.toMillis(deadline - System.nanoTime())
                    if (remaining <= 0) return false
                    it.soTimeout = remaining.toInt()
                    val read = input.read(reply, offset, reply.size - offset)
                    if (read < 0) return false
                    offset += read
                }
                frame[3] = '!'.code.toByte()
                reply.contentEquals(frame)
            }
        } catch (_: IOException) {
            false
        }
    }

    override fun close() = socket.close()
}
