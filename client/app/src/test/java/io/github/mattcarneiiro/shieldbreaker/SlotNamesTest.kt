package io.github.mattcarneiiro.shieldbreaker

import android.os.Looper
import android.widget.TextView
import java.util.UUID
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class SlotNamesTest {
    private val requests = SmallRequests()
    private lateinit var activity: MainActivity

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun use(vararg pieces: ScreenPiece, test: () -> Unit) = run {
        saveScreen(ScreenLayout("0123456789abcdef", listOf(ScreenPage("Home", pieces.toList()))))
    }.let { Robolectric.buildActivity(MainActivity::class.java).setup() }.use { controller ->
        activity = controller.get()
        activity.remote.attach(RemoteActions())
        activity.parts.forEach { it.attach(requests) }
        test()
    }

    private fun idle() = shadowOf(Looper.getMainLooper()).idle()

    /** The PC answers the waiting question about its slots. */
    private fun answer(vararg slots: Pair<RemoteAction, String?>) {
        val call = requireNotNull(requests.take("slots_list")) { "The tablet did not ask." }
        val sent = call.encode().decodeToString()
        val id = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
        val list = slots.joinToString { (action, name) ->
            """{"id":"${action.id}"${name?.let { ""","name":"$it"""" } ?: ""}}"""
        }
        requireNotNull(call.decode(("""{"version":1,"type":"slots_list_ack","requestId":"$id","status":"ok",""" +
            """"data":{"slots":[$list]}}""").toByteArray()))()
        idle()
    }

    private val bar get() = activity.findViewById<TextView>(R.id.action_result)

    @Test fun readsTheSharedExampleAndNothingElse() {
        val request = SlotsRequest(UUID.fromString("b4d8f1a6-3c29-4e57-9a10-6f2e8c5b7d31"))
        assertEquals(fixture("slots_list").filterNot(Char::isWhitespace), request.encode().decodeToString())
        val reply = fixture("slots_list_ack")
        assertEquals(DevOutcome.Reply(mapOf(RemoteAction.RUN_MACRO_1 to null, RemoteAction.OPEN_TARGET_1 to "Reports",
            RemoteAction.OPEN_TARGET_2 to null, RemoteAction.RUN_SCRIPT_1 to "nightly-backup")),
            request.decode(reply.toByteArray()))
        for ((from, to) in listOf("\"ok\"" to "\"failed\"", "open.slot2" to "open.slot1", "open.slot2" to "open.slot5",
            "open.slot2" to "app.notepad", "\"Reports\"" to "null", "\"Reports\"" to "7", "Reports" to " ",
            "Reports" to "a\\nb", "Reports" to "a".repeat(41), "\"name\": \"Reports\"" to "\"path\": \"Reports\"",
            "\"slots\"" to "\"truncated\": false, \"slots\"")) {
            val broken = reply.replace(from, to)
            assertNotEquals(from, reply, broken)
            assertNull(broken, request.decode(broken.toByteArray()))
        }
        assertNotNull(request.decode(reply.replace("Reports", "a".repeat(40)).toByteArray()))
    }

    @Test fun asksAgainWhenTheGrantsChange() = use {
        answer(RemoteAction.OPEN_TARGET_1 to "Reports")
        assertNull(requests.take("slots_list"))
        activity.remote.update(setOf(RemoteAction.OPEN_TARGET_1))
        answer(RemoteAction.OPEN_TARGET_1 to "Reports")
        activity.remote.update(setOf(RemoteAction.OPEN_TARGET_1))
        assertNull(requests.take("slots_list"))
    }

    @Test fun aPieceOfASlotHasTheNameThatThePcSent() = use(ScreenPiece("action:open.slot1", "Reports")) {
        assertEquals("Reports", activity.tile("action:open.slot1").text.toString())
    }

    @Test fun aPieceOfAnEmptySlotStaysDimmedAndSaysWhy() = use(ScreenPiece("action:macro.slot2")) {
        activity.remote.update(emptySet())
        answer(RemoteAction.OPEN_TARGET_1 to "Reports")
        val button = activity.tile("action:macro.slot2")
        assertTrue(button.blocked)
        assertEquals("Nothing to allow, so no lock", ShardButton.Mark.NONE, button.mark)
        assertEquals("Macro 2, nothing on the PC", button.contentDescription)

        button.performClick()
        idle()
        assertEquals("Nothing on the PC for Macro 2\n${activity.getString(R.string.slots_none_macros)}", bar.text.toString())
    }
}
