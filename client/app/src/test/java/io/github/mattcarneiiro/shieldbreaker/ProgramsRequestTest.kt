package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID
import org.junit.Assert.*
import org.junit.Test

class ProgramsRequestTest {
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
    private fun compact(json: String) = json.replace(Regex("\\s*\\n\\s*"), "").replace("\": ", "\":")
    private val list = ProgramsListRequest(0, UUID.fromString("1b7c2f9e-4a3d-4e51-9c0a-6f2b8d41a7c3"))
    private val open = ProgramOpenRequest("b13f21b52dd1787d", UUID.fromString("8e2a5c14-93bd-4f6a-b2e7-0d9c61f3a485"))
    private val editor = PcProgram("a4f86c1991922d8b", "Example editor")
    private val mail = PcProgram("b13f21b52dd1787d", "Mail")

    @Test fun sendsAndReadsTheSharedExamples() {
        assertEquals(compact(fixture("programs_list")), list.encode().decodeToString())
        assertEquals(DevOutcome.Reply(ProgramPage(ProgramListStatus.OK, "06449b53845bbba4", 2, listOf(editor, mail))),
            list.decode(fixture("programs_list_ack").toByteArray()))
        assertEquals(compact(fixture("programs_open")), open.encode().decodeToString())
        val reply = fixture("programs_open_ack")
        for (status in ProgramOpenStatus.entries)
            assertEquals(DevOutcome.Reply(status), open.decode(reply.replace("opened", status.wire).toByteArray()))
        assertEquals(DevOutcome.Blocked, open.decode(reply.replace("opened", "blocked").toByteArray()))
        assertNull(open.decode(reply.replace("opened", "ok").toByteArray()))
        assertNull(open.decode(reply.replace("\"status\"", "\"data\": {}, \"status\"").toByteArray()))
        assertNull(list.decode(reply.toByteArray()))
    }

    private fun listed(status: String, data: String? = null) = list.decode(("""{"version":1,"type":"programs_list_ack",""" +
        """"requestId":"1b7c2f9e-4a3d-4e51-9c0a-6f2b8d41a7c3","status":"$status"""" +
        (if (data == null) "}" else ""","data":$data}""")).toByteArray())

    private fun item(id: String = "a4f86c1991922d8b", name: String = "Example editor") = """{"id":"$id","name":"$name"}"""

    private fun page(items: List<String> = listOf(item()), total: Int = items.size, from: Int = 0,
                     version: String = "06449b53845bbba4") =
        """{"version":"$version","total":$total,"from":$from,"programs":[${items.joinToString(",")}]}"""

    @Test fun aListThatIsNotReadyHasNoData() {
        assertEquals(DevOutcome.Reply(ProgramPage(ProgramListStatus.LOADING)), listed("loading"))
        assertEquals(DevOutcome.Reply(ProgramPage(ProgramListStatus.FAILED)), listed("failed"))
        assertEquals(DevOutcome.Blocked, listed("blocked"))
        assertNull(listed("loading", page()))
        assertNull(listed("ok"))
        assertNull(listed("opened"))
    }

    @Test fun refusesAPageThatTheContractDoesNotAllow() {
        assertNotNull(listed("ok", page()))
        assertNotNull("An empty list", listed("ok", page(emptyList())))
        assertNotNull("The first of two pages", listed("ok", page(total = 2)))
        for (data in listOf(
            page(from = 1), page(version = "06449B53845BBBA4"), page(total = 2001),
            page(emptyList(), total = 3), page(listOf(item(), item("b13f21b52dd1787d")), total = 1),
            page(listOf(item(), item())), page(listOf(item("a4f8"))), page(listOf(item(name = ""))),
            page(listOf(item(name = "a".repeat(65)))), page(listOf(item(name = "a\\u0007"))),
            page(listOf("""{"id":"a4f86c1991922d8b","name":"Mail","path":"x"}""")),
            page(List(201) { item("%016x".format(it)) })))
            assertNull(data, listed("ok", data))
    }

    @Test fun searchIgnoresAccentsAndCapitalsAndPutsTheStartFirst() {
        assertEquals("configuracoes do windows", searchKey("Configurações do Windows"))
        val names = listOf("Meu álbum", "Álbum de fotos", "Calculadora", "ALBUM")
        assertEquals(listOf("Álbum de fotos", "ALBUM", "Meu álbum"), search(names, " álb ", ::searchKey))
        assertEquals(names, search(names, "  ", ::searchKey))
        assertEquals(emptyList<String>(), search(names, "zz", ::searchKey))
    }
}
