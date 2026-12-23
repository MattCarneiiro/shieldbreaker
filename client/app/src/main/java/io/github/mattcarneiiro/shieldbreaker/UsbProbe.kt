package io.github.mattcarneiiro.shieldbreaker

import java.io.Closeable
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Socket
import java.nio.ByteBuffer
import java.net.SocketTimeoutException
import java.util.concurrent.TimeUnit

/** One short diagnostic exchange over an existing adb reverse mapping. */
internal class UsbProbe(private val port: Int = 38471) : Closeable {
    private val socket = Socket()

    fun check(): Boolean {
        val handshake = Handshake()
        val body = handshake.hello()
        val frame = ByteBuffer.allocate(4 + body.size).putInt(body.size).put(body).array()
        return try {
            socket.use {
                it.connect(InetSocketAddress("127.0.0.1", port), 1500)
                it.getOutputStream().write(frame)
                val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(3)
                val size = ByteBuffer.wrap(readExactly(4, deadline)).int
                if (size !in 1..Handshake.MAX_BYTES) return false
                handshake.accepts(readExactly(size, deadline))
            }
        } catch (_: IOException) {
            false
        }
    }

    private fun readExactly(size: Int, deadline: Long): ByteArray {
        val buffer = ByteArray(size)
        val input = socket.getInputStream()
        var offset = 0
        while (offset < size) {
            val remaining = TimeUnit.NANOSECONDS.toMillis(deadline - System.nanoTime())
            if (remaining <= 0) throw SocketTimeoutException()
            socket.soTimeout = remaining.toInt()
            val read = input.read(buffer, offset, size - offset)
            if (read < 0) throw java.io.EOFException()
            offset += read
        }
        return buffer
    }

    override fun close() = socket.close()
}
