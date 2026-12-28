package io.github.mattcarneiiro.shieldbreaker

import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import java.util.UUID

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class TaskRequestTest {
    private val listId = UUID.fromString("f3a1c2d4-5b6e-4f70-8a91-2c3d4e5f6a7b")
    private val runId = UUID.fromString("6d2f8b14-9c3a-4e57-b0d8-1a4c7e92f563")
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
    private fun list(text: String) = TaskListRequest(listId).decode(text.toByteArray())
    private fun run(text: String) = TaskRunRequest(TaskKind.TASK, "Lint", runId).decode(text.toByteArray())

    private fun listAck(data: String, status: String = "ok") =
        """{"version":1,"type":"tasks_list_ack","requestId":"$listId","status":"$status","data":$data}"""

    private fun data(tasks: String = "[]", last: String = "null", project: String = "\"P\"") =
        """{"project":$project,"tasks":$tasks,"last":$last}"""

    private fun last(state: String, exit: String, seconds: String = "3") =
        """{"name":"a","kind":"task","state":"$state","exitCode":$exit,"seconds":$seconds}"""

    @Test fun matchesTheContractFixtures() {
        fun compact(name: String) = fixture(name).filterNot(Char::isWhitespace)
        assertEquals(compact("tasks_list"), TaskListRequest(listId).encode().decodeToString())
        assertEquals(compact("tasks_run"), TaskRunRequest(TaskKind.TASK, "Lint", runId).encode().decodeToString())
        assertEquals(DevOutcome.Reply(TaskListReply("ShieldBreaker", listOf(TaskEntry("Lint", TaskKind.TASK)),
            LastRun("Lint", TaskKind.TASK, RunState.FAILED, 1, 12))), list(fixture("tasks_list_ack")))
        assertEquals(DevOutcome.Reply(RunStatus.STARTED), run(fixture("tasks_run_ack")))
    }

    @Test fun readsEveryStatusAndState() {
        val noProject = """{"version":1,"type":"tasks_list_ack","requestId":"$listId","status":"no_project"}"""
        assertEquals(DevOutcome.Reply(TaskListReply(null)), list(noProject))
        assertEquals(DevOutcome.Reply(TaskListReply("P")), list(listAck(data())))
        for ((state, exit) in listOf("running" to "null", "succeeded" to "0", "failed" to "-1073741510",
            "timed_out" to "null", "stopped" to "null")) {
            val reply = list(listAck(data(last = last(state, exit)))) as DevOutcome.Reply
            assertEquals(state, reply.value.last!!.state.wire)
            assertEquals(exit.toIntOrNull(), reply.value.last!!.exitCode)
        }
        for (status in RunStatus.entries) {
            val ack = """{"version":1,"type":"tasks_run_ack","requestId":"$runId","status":"${status.wire}"}"""
            assertEquals(DevOutcome.Reply(status), run(ack))
        }
        assertEquals(DevOutcome.Blocked,
            run("""{"version":1,"type":"tasks_run_ack","requestId":"$runId","status":"blocked"}"""))
    }

    @Test fun rejectsListsOutsideTheContract() {
        val task = """{"name":"a","kind":"task"}"""
        val many = (1..9).joinToString(",", "[", "]") { """{"name":"t$it","kind":"task"}""" }
        for (bad in listOf(
            "{}", "[]", data(tasks = "{}"), data(tasks = "[1]"), data(tasks = many), data(tasks = "[$task,$task]"),
            data(tasks = """[{"name":"a"}]"""), data(tasks = """[{"name":"a","kind":"deploy"}]"""),
            data(tasks = """[{"name":"a|b","kind":"task"}]"""),
            data(tasks = """[{"name":"a","kind":"task","program":"x"}]"""),
            data(project = "null"), data(project = "\"\""), data(project = "1"),
            data(last = "1"), data(last = "{}"), data(last = last("done", "null")),
            data(last = last("succeeded", "1")), data(last = last("succeeded", "null")),
            data(last = last("failed", "0")), data(last = last("failed", "null")),
            data(last = last("running", "0")), data(last = last("stopped", "1")),
            data(last = last("failed", "2147483648")), data(last = last("failed", "\"1\"")),
            data(last = last("running", "null", "-1")), data(last = last("running", "null", "null")),
            """{"project":"P","tasks":[]}""", """{"project":"P","tasks":[],"last":null,"path":"C:"}"""
        )) assertNull(bad, list(listAck(bad)))
        assertNull(list(listAck(data(), status = "no_project")))
        assertNull(list(listAck(data(), status = "failed")))
        assertNull(list("""{"version":1,"type":"tasks_list_ack","requestId":"$listId","status":"ok"}"""))
        assertNull(TaskListRequest().decode(fixture("tasks_list_ack").toByteArray()))
        assertNull(list(listAck(data()) + " ".repeat(TaskListRequest.MAX_REPLY_BYTES)))
    }

    @Test fun rejectsRunRepliesOutsideTheContract() {
        val ack = fixture("tasks_run_ack")
        assertNull(run(ack.replace("started", "done")))
        assertNull(run(ack.replace("\"started\"", "\"started\",\"data\":{}")))
        assertNull(run(ack.replace("tasks_run_ack", "tasks_list_ack")))
        assertNull(TaskRunRequest(TaskKind.TASK, "Lint").decode(ack.toByteArray()))
    }

    @Test fun testRunsUseTheirOwnType() {
        val id = UUID.fromString("0b7c4a19-2e8d-4f36-9c51-7a0d3b6e8f24")
        fun request(kind: TaskKind) = TaskRunRequest(kind, "Unit", id)
        assertEquals(fixture("tests_run").filterNot(Char::isWhitespace), request(TaskKind.TEST).encode().decodeToString())
        val ack = fixture("tests_run_ack").toByteArray()
        assertEquals(DevOutcome.Reply(RunStatus.STARTED), request(TaskKind.TEST).decode(ack))
        assertNull(request(TaskKind.TASK).decode(ack))
        val reply = list(listAck(data("""[{"name":"Unit","kind":"test"}]"""))) as DevOutcome.Reply
        assertEquals(listOf(TaskEntry("Unit", TaskKind.TEST)), reply.value.tasks)
    }

    @Test fun buildRunsUseTheirOwnType() {
        val id = UUID.fromString("c94e1f7a-5d20-4b8c-a3e6-18f2b9d4076c")
        fun request(kind: TaskKind) = TaskRunRequest(kind, "Release", id)
        assertEquals(fixture("builds_run").filterNot(Char::isWhitespace), request(TaskKind.BUILD).encode().decodeToString())
        val ack = fixture("builds_run_ack").toByteArray()
        assertEquals(DevOutcome.Reply(RunStatus.STARTED), request(TaskKind.BUILD).decode(ack))
        assertNull(request(TaskKind.TASK).decode(ack))
        val reply = list(listAck(data("""[{"name":"Release","kind":"build"}]"""))) as DevOutcome.Reply
        assertEquals(listOf(TaskEntry("Release", TaskKind.BUILD)), reply.value.tasks)
    }

    @Test fun acceptsTheLargestList() {
        val name = "漢".repeat(31)
        val tasks = (1..8).joinToString(",", "[", "]") { """{"name":"$name$it","kind":"task"}""" }
        val last = """{"name":"${name}1","kind":"task","state":"failed","exitCode":-2147483648,"seconds":1800}"""
        val text = listAck(data(tasks, last, "\"${name}語\""))
        assertTrue(text.toByteArray().size > ProbeRequest.MAX_BYTES)
        assertNotNull(list(text))
    }
}
