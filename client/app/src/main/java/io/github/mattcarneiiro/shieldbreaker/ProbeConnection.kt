package io.github.mattcarneiiro.shieldbreaker

import java.io.Closeable
import java.io.IOException
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.nio.ByteBuffer
import java.net.SocketTimeoutException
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

    private fun send(request: ProbeRequest, target: InetSocketAddress, tls: SSLSocketFactory?): ProbeReply? {
        val body = request.encode()
        val frame = ByteBuffer.allocate(4 + body.size).putInt(body.size).put(body).array()
        return try {
            socket.use { raw ->
                raw.connect(target, if (target.address.isLoopbackAddress) 1500 else 3000)
                val connection = if (tls == null) raw else {
                    val secure = tls.createSocket(raw, target.address.hostAddress, target.port, true) as SSLSocket
                    secure.enabledProtocols = arrayOf("TLSv1.2")
                    secure.soTimeout = 6000
                    secure.startHandshake()
                    secure
                }
                connection.use {
                    it.getOutputStream().write(frame)
                    val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(3)
                    val size = ByteBuffer.wrap(it.readExactly(4, deadline)).int
                    if (size !in 1..ProbeRequest.MAX_BYTES) return null
                    request.decode(it.readExactly(size, deadline))
                }
            }
        } catch (_: IOException) {
            null
        }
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
}
