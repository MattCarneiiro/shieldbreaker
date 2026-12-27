package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID
import org.junit.Assert.*
import org.junit.Test

class WslRequestsTest {
    private val listId = UUID.fromString("c1f3a9d2-5b74-4e8a-9c31-7d2f6a0b8e45")
    private val openId = UUID.fromString("7a0d4c6e-1f29-4b3d-a58e-92c6b1d4f037")
    private val list = WslListRequest(listId)
    private val open = WslOpenRequest("Ubuntu", openId)
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun entry(name: String = "Ubuntu", version: String = "2", running: String = "true",
                      default: String = "false") =
        """{"name":"$name","version":$version,"running":$running,"default":$default}"""

    private fun listed(vararg entries: String, tail: String = ""","truncated":false""") =
        ack("wsl_list", listId, """"status":"ok","data":{"distributions":[${entries.joinToString(",")}]$tail}""")

    private fun ack(type: String, id: UUID, tail: String) =
        """{"version":1,"type":"${type}_ack","requestId":"$id",$tail}""".toByteArray()

    @Test fun matchesTheContractFixtures() {
        assertEquals(fixture("wsl_list").filterNot(Char::isWhitespace), list.encode().decodeToString())
        assertEquals(fixture("wsl_open").filterNot(Char::isWhitespace), open.encode().decodeToString())
        assertEquals(DevOutcome.Reply(WslList(WslListStatus.OK, listOf(
            WslDistribution("Ubuntu", 2, running = true, isDefault = true),
            WslDistribution("Debian", 1, running = false, isDefault = false)))),
            list.decode(fixture("wsl_list_ack").toByteArray()))
        assertEquals(DevOutcome.Reply(WslOpened(WslOpenStatus.OPENED, "ShieldBreaker")),
            open.decode(fixture("wsl_open_ack").toByteArray()))
    }

    @Test fun readsEmptyAndTruncatedListsAndTheHomeFolder() {
        assertEquals(DevOutcome.Reply(WslList(WslListStatus.OK)), list.decode(listed()))
        assertEquals(DevOutcome.Reply(WslList(WslListStatus.OK, emptyList(), truncated = true)),
            list.decode(listed(tail = ""","truncated":true""")))
        val home = ack("wsl_open", openId, """"status":"opened","data":{"distribution":"Ubuntu","project":null}""")
        assertEquals(DevOutcome.Reply(WslOpened(WslOpenStatus.OPENED)), open.decode(home))
    }

    @Test fun acceptsAReplyUpToItsOwnFrameLimit() {
        val large = listed(*Array(16) { entry("$it".padStart(2, '0') + "x".repeat(40)) })
        assertTrue(large.size in ProbeRequest.MAX_BYTES + 1..2048)
        assertNotNull(list.decode(large))
        // The same valid reply, padded past the frame limit.
        assertNull(list.decode(large + " ".repeat(2049 - large.size).toByteArray()))
    }

    @Test fun readsErrorStatusesWithoutData() {
        for (status in WslListStatus.entries.filter { it != WslListStatus.OK }) {
            assertEquals(DevOutcome.Reply(WslList(status)),
                list.decode(ack("wsl_list", listId, """"status":"${status.wire}"""")))
            assertNull(list.decode(ack("wsl_list", listId, """"status":"${status.wire}","data":{}""")))
        }
        for (status in WslOpenStatus.entries.filter { it != WslOpenStatus.OPENED }) {
            assertEquals(DevOutcome.Reply(WslOpened(status)),
                open.decode(ack("wsl_open", openId, """"status":"${status.wire}"""")))
            assertNull(open.decode(ack("wsl_open", openId, """"status":"${status.wire}","data":{}""")))
        }
        assertEquals(DevOutcome.Blocked, list.decode(ack("wsl_list", listId, """"status":"blocked"""")))
        assertEquals(DevOutcome.Blocked, open.decode(ack("wsl_open", openId, """"status":"blocked"""")))
    }

    @Test fun rejectsListsOutsideTheContract() {
        for (bad in listOf(
            entry(""), entry("-x"), entry("a\\nb"), entry("a\\u0085b"), entry("x".repeat(65)),
            entry(version = "3"), entry(version = "0"), entry(version = "\"2\""), entry(running = "1"),
            entry(default = "null"), """{"name":"Ubuntu","version":2,"running":true}""",
            entry().dropLast(1) + ""","path":"C:"}""", "\"Ubuntu\"", "null"
        )) assertNull(bad, list.decode(listed(bad)))
        assertNull(list.decode(listed(entry(), entry())))
        assertNull(list.decode(listed(entry("a", default = "true"), entry("b", default = "true"))))
        assertNull(list.decode(listed(*Array(17) { entry("d$it") })))
        for (tail in listOf("", ""","truncated":0""", ""","truncated":false,"extra":1"""))
            assertNull(tail, list.decode(listed(entry(), tail = tail)))
        for (tail in listOf(""""status":"ok"""", """"status":"ok","data":{"distributions":{},"truncated":false}""",
            """"status":"opened"""", """"status":"ok","data":null"""))
            assertNull(tail, list.decode(ack("wsl_list", listId, tail)))
        assertNull(WslListRequest().decode(listed()))
    }

    @Test fun rejectsOpenRepliesOutsideTheContract() {
        for (data in listOf(
            """{"distribution":"Debian","project":null}""", """{"distribution":"Ubuntu"}""",
            """{"distribution":"Ubuntu","project":"C:\\secret"}""", """{"distribution":"Ubuntu","project":""}""",
            """{"distribution":"Ubuntu","project":1}""", """{"distribution":"Ubuntu","project":null,"path":"x"}"""
        )) assertNull(data, open.decode(ack("wsl_open", openId, """"status":"opened","data":$data""")))
        assertNull(open.decode(ack("wsl_open", openId, """"status":"opened"""")))
        assertNull(open.decode(ack("wsl_open", openId, """"status":"ok"""")))
        assertNull(open.decode(ack("wsl_list", openId, """"status":"failed"""")))
    }
}
