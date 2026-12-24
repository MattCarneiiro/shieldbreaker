package io.github.mattcarneiiro.shieldbreaker

import java.io.DataInputStream
import java.net.InetAddress
import java.net.ServerSocket
import java.nio.ByteBuffer
import java.util.UUID
import java.util.concurrent.FutureTask
import java.util.concurrent.TimeUnit
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class UsbProbeTest {
    private fun frame(text: String): ByteArray {
        val bytes = text.toByteArray()
        return ByteBuffer.allocate(4 + bytes.size).putInt(bytes.size).put(bytes).array()
    }

    private fun exchange(reply: (String) -> ByteArray): Boolean {
        ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { server ->
            server.soTimeout = 4000
            val probe = ProbeConnection(server.localPort)
            val task = FutureTask { probe.exchange(ProbeRequest()) != null }
            Thread(task).start()
            server.accept().use { peer ->
                peer.soTimeout = 4000
                val input = DataInputStream(peer.getInputStream())
                val size = input.readInt()
                assertTrue(size in 1..1024)
                val request = ByteArray(size).also { input.readFully(it) }.decodeToString()
                val id = UUID.fromString(request.substringAfter("\"requestId\":\"").substringBefore('"'))
                assertEquals(4, id.version())
                assertEquals(2, id.variant())
                val bytes = reply(request)
                peer.getOutputStream().write(bytes, 0, 2)
                peer.getOutputStream().write(bytes, 2, bytes.size - 2)
            }
            return task.get(5, TimeUnit.SECONDS)
        }
    }

    @Test
    fun acceptsOnlyTheResponseForThisProbe() {
        val ids = mutableSetOf<String>()
        repeat(2) {
            assertTrue(exchange {
                assertTrue(ids.add(it))
                frame(it.replace("hello", "hello_ack"))
            })
        }
    }

    @Test
    fun rejectsEcho() {
        assertFalse(exchange { frame(it) })
    }

    @Test
    fun rejectsWrongId() {
        assertFalse(exchange {
            frame(it.replace("hello", "hello_ack").replace(Regex("[0-9a-f-]{36}"), UUID.randomUUID().toString()))
        })
    }

    @Test
    fun rejectsTruncatedResponse() {
        assertFalse(exchange { frame(it.replace("hello", "hello_ack")).copyOf(19) })
    }

    @Test
    fun rejectsInvalidLengthBeforeReadingBody() {
        for (size in listOf(-1, 0, 1025, Int.MAX_VALUE)) {
            assertFalse(exchange { ByteBuffer.allocate(4).putInt(size).array() })
        }
    }

    @Test
    fun matchesSharedContractExamples() {
        val hello = fixture("hello")
        assertEquals(hello.filterNot { it.isWhitespace() }, handshake.encode().decodeToString())
        assertTrue(handshake.accepts(fixture("hello_ack").toByteArray()))
        assertTrue(handshake.accepts("""{"type":"hello_ack","requestId":"$exampleId","version":1}""".toByteArray()))
    }

    @Test
    fun rejectsInvalidMessages() {
        val ack = fixture("hello_ack").trim()
        val fields = ack.drop(1)
        for (invalid in listOf(
            ack.replace("1,", "2,"), ack.replace("1,", "\"1\","), ack.replace("1,", "1.0,"),
            ack.replace("hello_ack", "host.exit"), ack.replace("hello_ack", "hello"),
            ack.replace(exampleId, exampleId.uppercase()), ack.replace("hello_ack", "\\uXXXX"),
            """{"version":1,$fields""", """{"extra":1,$fields""", """{"\u0074ype":"hello_ack",$fields""",
            """{"version":1,"type":"hello_ack"}""", ack + ack, ack.dropLast(1),
            "/* comment */$ack", "[]", "null", "{}", "", "\uFEFF$ack"
        )) assertFalse(invalid, handshake.accepts(invalid.toByteArray()))
        assertFalse(handshake.accepts(byteArrayOf(0xC0.toByte(), 0xAF.toByte())))
    }

    private val exampleId = "e18c4aa5-b577-4e78-9fb7-3b68516a60b6"
    private val handshake = ProbeRequest(UUID.fromString(exampleId))
    private fun ProbeRequest.accepts(bytes: ByteArray) = decode(bytes) != null

    @Test
    fun identifyIsSeparateFromHelloAndMatchesOnlyItsOwnReply() {
        val installation = UUID.fromString("3fd720e6-762f-421f-a8bb-98e9601a104f")
        val request = ProbeRequest(UUID.fromString(exampleId), installation)
        assertEquals(fixture("identify").filterNot { it.isWhitespace() }, request.encode().decodeToString())
        val ack = fixture("identify_ack").trim()
        assertEquals(1, request.decode(ack.toByteArray())?.deviceNumber)
        assertFalse(handshake.accepts(ack.toByteArray()))
        assertFalse(request.accepts(fixture("hello_ack").toByteArray()))
        val next = ProbeRequest(installationId = installation)
        assertFalse(next.accepts(ack.toByteArray()))
        assertTrue(next.encode().decodeToString().contains(installation.toString()))
        for (number in listOf("0", "-1", "65", "1.0", "\"1\"", "null")) {
            assertFalse(request.accepts(ack.replace("Number\": 1", "Number\": $number").toByteArray()))
        }
        assertFalse(request.accepts(("""{"deviceNumber":1,""" + ack.drop(1)).toByteArray()))
    }
    private fun fixture(name: String) =
        requireNotNull(javaClass.getResource("/$name.json")).readText()
}
