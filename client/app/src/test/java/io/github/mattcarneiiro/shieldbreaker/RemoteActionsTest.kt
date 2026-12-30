package io.github.mattcarneiiro.shieldbreaker

import java.io.EOFException
import java.net.ProtocolException
import java.util.UUID
import org.junit.Assert.*
import org.junit.Test

class RemoteActionsTest {
    private val id = UUID.fromString("abbbf18d-c313-4c48-95d2-0964ba9a8392")
    private val request = ProbeRequest(id, action = RemoteAction.INCREMENT)
    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
    private val ack = fixture("execute_feedback_ack")

    @Test
    fun sharedExamplesMatchOnlyOneRequestAndAction() {
        assertEquals(fixture("execute_feedback").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(ActionFeedback(ActionStatus.EXECUTED, 2), request.decode(ack.toByteArray())?.feedback)
        for (status in listOf(ActionStatus.DENIED, ActionStatus.DUPLICATE, ActionStatus.LIMIT)) {
            val denied = fixture("execute_ack").replace("executed", status.wireName)
            assertEquals(ActionFeedback(status), request.decode(denied.toByteArray())?.feedback)
            assertNull(request.decode(ack.replace("executed", status.wireName).toByteArray()))
        }
        assertNull(ProbeRequest(action = RemoteAction.INCREMENT).decode(ack.toByteArray()))
        assertNull(ProbeRequest(id, action = RemoteAction.RESET).decode(ack.toByteArray()))
        assertNull(ProbeRequest(id, stateFor = Transport.USB).decode(ack.toByteArray()))
        assertNull(request.decode(fixture("execute_ack").replace("executed", "failed").toByteArray()))
        assertThrows(IllegalArgumentException::class.java) {
            ProbeRequest(heartbeat = true, action = RemoteAction.RESET)
        }
    }

    @Test
    fun shortcutHasAnExplicitRequestTypeAndStatusWithoutCounterData() {
        val shortcut = ProbeRequest(id, action = RemoteAction.SELECT_ALL)
        val reply = fixture("execute_shortcut_ack")
        assertEquals(fixture("execute_shortcut").filterNot(Char::isWhitespace), shortcut.encode().decodeToString())
        for (status in ActionStatus.entries) {
            val result = reply.replace("executed", status.wireName)
            assertEquals(ActionFeedback(status), shortcut.decode(result.toByteArray())?.feedback)
        }
        assertNull(shortcut.decode(reply.replace("{", "{\"counterValue\":1,").toByteArray()))
        assertNull(shortcut.decode(reply.replace("{", "{\"output\":\"extra\",").toByteArray()))
        assertNull(ProbeRequest(id, action = RemoteAction.FIND).decode(reply.toByteArray()))
        assertNull(request.decode(reply.toByteArray()))
    }

    @Test
    fun applicationLaunchHasItsOwnFeedbackModeAndStrictAcknowledgement() {
        val notepad = ProbeRequest(id, action = RemoteAction.OPEN_NOTEPAD)
        val calculator = ProbeRequest(id, action = RemoteAction.OPEN_CALCULATOR)
        val reply = fixture("execute_launch_ack")
        assertEquals(fixture("execute_launch").filterNot(Char::isWhitespace), notepad.encode().decodeToString())
        for (status in ActionStatus.entries) {
            val outcome = reply.replace("executed", status.wireName)
            assertEquals(ActionFeedback(status), notepad.decode(outcome.toByteArray())?.feedback)
        }
        assertNull(calculator.decode(reply.toByteArray()))
        assertEquals(ActionFeedback(ActionStatus.EXECUTED),
            calculator.decode(reply.replace("app.notepad", "app.calculator").toByteArray())?.feedback)
        assertNull(notepad.decode(reply.replace("{", "{\"counterValue\":1,").toByteArray()))
        assertNull(notepad.decode(reply.replace("{", "{\"output\":\"extra\",").toByteArray()))
    }

    @Test
    fun targetSlotsSendOnlyTheSlotIdWithLaunchFeedback() {
        val openId = UUID.fromString("5d2f7c1e-8a4b-4f3e-9c61-2b7e0d9a4f18")
        val first = ProbeRequest(openId, action = RemoteAction.OPEN_TARGET_1)
        val reply = fixture("execute_open_ack")
        assertEquals(fixture("execute_open").filterNot(Char::isWhitespace), first.encode().decodeToString())
        for (status in ActionStatus.entries) {
            assertEquals(ActionFeedback(status), first.decode(reply.replace("executed", status.wireName).toByteArray())?.feedback)
        }
        assertNull(ProbeRequest(openId, action = RemoteAction.OPEN_TARGET_2).decode(reply.toByteArray()))
        assertNull(first.decode(reply.replace("{", "{\"counterValue\":1,").toByteArray()))
        assertNull(first.decode(reply.replace("{", "{\"path\":\"C:\\\\x\",").toByteArray()))
        val slots = RemoteAction.entries.filter { it.opensTarget }
        assertEquals(listOf("open.slot1", "open.slot2", "open.slot3", "open.slot4"), slots.map { it.id })
        assertTrue(slots.all { it.feedbackKind == ActionFeedbackKind.LAUNCH })
        for (slot in slots) assertFalse(ProbeRequest(action = slot).encode().decodeToString().contains("path"))
    }

    @Test
    fun scriptSlotsUseTheirOwnFeedbackModeAndSendNoScriptData() {
        val scriptId = UUID.fromString("c41e9a27-3b6d-4d85-a0f2-7e5b18c96d30")
        val first = ProbeRequest(scriptId, action = RemoteAction.RUN_SCRIPT_1)
        val reply = fixture("execute_script_ack")
        assertEquals(fixture("execute_script").filterNot(Char::isWhitespace), first.encode().decodeToString())
        for (status in ActionStatus.entries) {
            assertEquals(ActionFeedback(status), first.decode(reply.replace("executed", status.wireName).toByteArray())?.feedback)
        }
        assertNull(ProbeRequest(scriptId, action = RemoteAction.RUN_SCRIPT_2).decode(reply.toByteArray()))
        assertNull(ProbeRequest(scriptId, action = RemoteAction.OPEN_TARGET_1).decode(reply.toByteArray()))
        assertNull(first.decode(reply.replace("{", "{\"counterValue\":1,").toByteArray()))
        assertNull(first.decode(reply.replace("{", "{\"output\":\"done\",").toByteArray()))
        val slots = RemoteAction.entries.filter { it.feedbackKind == ActionFeedbackKind.SCRIPT }
        assertEquals(listOf("script.slot1", "script.slot2", "script.slot3", "script.slot4"), slots.map { it.id })
        for (slot in slots) {
            val encoded = ProbeRequest(action = slot).encode().decodeToString()
            assertTrue(encoded.endsWith("\"actionId\":\"${slot.id}\",\"feedback\":\"script\"}"))
        }
    }

    @Test
    fun macroSlotsUseTheirOwnFeedbackModeAndSendNoSteps() {
        val macroId = UUID.fromString("7f3b2d91-5c4e-4a86-b1d0-9e6a3c8f2b47")
        val first = ProbeRequest(macroId, action = RemoteAction.RUN_MACRO_1)
        val reply = fixture("execute_macro_ack")
        assertEquals(fixture("execute_macro").filterNot(Char::isWhitespace), first.encode().decodeToString())
        for (status in ActionStatus.entries) {
            assertEquals(ActionFeedback(status), first.decode(reply.replace("executed", status.wireName).toByteArray())?.feedback)
        }
        assertNull(ProbeRequest(macroId, action = RemoteAction.RUN_MACRO_2).decode(reply.toByteArray()))
        assertNull(ProbeRequest(macroId, action = RemoteAction.RUN_SCRIPT_1).decode(reply.toByteArray()))
        assertNull(first.decode(reply.replace("{", "{\"counterValue\":1,").toByteArray()))
        assertNull(first.decode(reply.replace("{", "{\"steps\":3,").toByteArray()))
        val slots = RemoteAction.entries.filter { it.feedbackKind == ActionFeedbackKind.MACRO }
        assertEquals(listOf("macro.slot1", "macro.slot2", "macro.slot3", "macro.slot4"), slots.map { it.id })
        for (slot in slots) {
            val encoded = ProbeRequest(action = slot).encode().decodeToString()
            assertTrue(encoded.endsWith("\"actionId\":\"${slot.id}\",\"feedback\":\"macro\"}"))
        }
    }

    @Test
    fun mediaKeysUseTheirOwnFeedbackModeAndSendNoKeyData() {
        val mediaId = UUID.fromString("2b8e6f04-91d7-4c3a-8f52-d06b7a1e9c35")
        val playPause = ProbeRequest(mediaId, action = RemoteAction.MEDIA_PLAY_PAUSE)
        val reply = fixture("execute_media_ack")
        assertEquals(fixture("execute_media").filterNot(Char::isWhitespace), playPause.encode().decodeToString())
        for (status in ActionStatus.entries) {
            assertEquals(ActionFeedback(status), playPause.decode(reply.replace("executed", status.wireName).toByteArray())?.feedback)
        }
        assertNull(ProbeRequest(mediaId, action = RemoteAction.MEDIA_NEXT).decode(reply.toByteArray()))
        assertNull(ProbeRequest(mediaId, action = RemoteAction.SELECT_ALL).decode(reply.toByteArray()))
        assertNull(playPause.decode(reply.replace("{", "{\"counterValue\":1,").toByteArray()))
        assertNull(playPause.decode(reply.replace("{", "{\"volume\":50,").toByteArray()))
        val keys = RemoteAction.entries.filter { it.feedbackKind == ActionFeedbackKind.MEDIA }
        assertEquals(listOf("media.playpause", "media.next", "media.previous", "media.mute", "media.volumeup",
            "media.volumedown"), keys.map { it.id })
        for (key in keys) {
            val encoded = ProbeRequest(action = key).encode().decodeToString()
            assertTrue(encoded.endsWith("\"actionId\":\"${key.id}\",\"feedback\":\"media\"}"))
        }
    }

    @Test
    fun valueMustMatchTheActionAndUseUnsignedIntegerSpelling() {
        val reset = ProbeRequest(id, action = RemoteAction.RESET)
        val clear = ack.replace("counter.increment", "counter.reset")
        assertNull(reset.decode(clear.toByteArray()))
        assertEquals(0L, reset.decode(clear.replace(": 2", ": 0").toByteArray())?.feedback?.counterValue)
        assertNull(request.decode(fixture("execute_ack").toByteArray()))
        assertEquals(Long.MAX_VALUE, request.decode(ack.replace(": 2", ": ${Long.MAX_VALUE}").toByteArray())?.feedback?.counterValue)
        for (value in listOf("0", "-1", "1.0", "1e2", "9223372036854775808", "\"1\"", "null", "false")) {
            assertNull(request.decode(ack.replace(": 2", ": $value").toByteArray()))
        }
        assertNull(request.decode(ack.replace("{", "{\"counterValue\":2,").toByteArray()))
    }

    @Test
    fun invalidResultsNeverSignalSuccess() {
        for (invalid in listOf(
            ack.replace("executed", "ok"), ack.replace("execute_ack", "execute"),
            ack.replace("{", "{\"status\":\"executed\","),
            ack.replace("{", "{\"output\":\"extra\","),
            ack.replace("\"status\"", "\"other\""),
            ack.replace("counter.increment", "host.exit"),
            fixture("execute")
        )) assertNull(request.decode(invalid.toByteArray()))
    }

    @Test
    fun oneOutstandingRequestAndNoReplayAfterLoss() {
        val actions = RemoteActions()
        assertTrue(actions.submit(RemoteAction.INCREMENT))
        assertFalse(actions.submit(RemoteAction.RESET))
        assertThrows(EOFException::class.java) {
            actions.processNext(0) {
                assertFalse(actions.submit(RemoteAction.INCREMENT))
                throw EOFException()
            }
        }
        actions.close()
        assertFalse(actions.submit(RemoteAction.RESET))
        val next = RemoteActions()
        assertNull(next.processNext(0) { error("Unexpected replay") })
        assertTrue(next.submit(RemoteAction.RESET))
        assertThrows(ProtocolException::class.java) { next.processNext(0) { ProbeReply() } }
        next.close()
    }

    @Test
    fun queuedWorkIsDiscardedOnClose() {
        val actions = RemoteActions()
        assertTrue(actions.submit(RemoteAction.INCREMENT))
        actions.close()
        assertNull(actions.processNext(0) { error("Unexpected send") })
    }

    @Test(timeout = 10_000)
    fun aMovementEndsTheWaitOfTheWorkerAtOnce() {
        RemoteActions().use { actions ->
            val input = InputQueue(actions.wake)
            val worker = Thread { actions.processNext(java.util.concurrent.TimeUnit.MINUTES.toNanos(5)) { error("No action") } }
            worker.start()
            input.move(1, 1)
            worker.join()
            assertFalse(input.isEmpty)
        }
    }
}
