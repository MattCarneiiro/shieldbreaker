package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.RadioButton
import android.widget.TextView
import java.util.UUID
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class SlotNamesTest {
    private val requests = SmallRequests()
    private lateinit var activity: MainActivity

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun use(test: () -> Unit) = Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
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

    private fun usual() = answer(RemoteAction.OPEN_TARGET_1 to "Reports", RemoteAction.OPEN_TARGET_2 to null,
        RemoteAction.RUN_SCRIPT_1 to "nightly-backup-of-the-whole-computer")

    private fun tile(screen: Int, action: RemoteAction) =
        activity.findViewById<View>(screen).findViewWithTag<ShardButton>(action)

    private fun texts(view: View): List<String> = when {
        view.visibility != View.VISIBLE -> emptyList()
        view is ViewGroup -> (0 until view.childCount).flatMap { texts(view.getChildAt(it)) }
        else -> listOf((view as? TextView)?.text?.toString().orEmpty())
    }

    private val bar get() = activity.findViewById<TextView>(R.id.action_result)
    /** The names of the buttons as the tablet keeps them on its disk. */
    private val stored: List<String> get() {
        val pages = DeckPages(DeckLayoutStore(activity).load()!!.pages, "Home")
        return pages.pages.flatMap(pages::buttonsOn).map { it.name }
    }
    private val dialog get() = ShadowAlertDialog.getLatestAlertDialog() as AlertDialog
    private val field get() = dialog.findViewById<EditText>(R.id.button_input)

    private fun option(action: RemoteAction): RadioButton? =
        (field.parent as ViewGroup).getChildAt(1).findViewWithTag(action)

    private fun confirm() {
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
        idle()
    }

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

    @Test fun controlAndTheCatalogueCallTheSlotsAsThePcDoesAndHideTheEmptyOnes() = use {
        activity.tap(R.id.place_control)
        assertEquals("Until the PC answers, as before", "Target 3", tile(R.id.control_groups, RemoteAction.OPEN_TARGET_3).text)
        usual()

        for (screen in listOf(R.id.control_groups, R.id.catalogue)) {
            if (screen == R.id.catalogue) activity.tap(R.id.place_add)
            assertEquals("Reports", tile(screen, RemoteAction.OPEN_TARGET_1).text)
            assertEquals("Target 1", tile(screen, RemoteAction.OPEN_TARGET_1).detail)
            // Filled, but not allowed yet.
            assertEquals("Target 2", tile(screen, RemoteAction.OPEN_TARGET_2).text)
            assertNull(tile(screen, RemoteAction.OPEN_TARGET_2).detail)
            assertEquals(View.VISIBLE, tile(screen, RemoteAction.OPEN_TARGET_2).visibility)
            assertEquals(View.GONE, tile(screen, RemoteAction.OPEN_TARGET_3).visibility)
            assertEquals("nightly-backup-of-the-whole-computer", tile(screen, RemoteAction.RUN_SCRIPT_1).text)
            val shown = texts(activity.findViewById(screen))
            assertTrue("$shown", activity.getString(R.string.slots_none_macros) in shown)
            assertFalse("$shown", activity.getString(R.string.slots_none_files) in shown)
            assertFalse("$shown", "Macro 1" in shown)
        }

        activity.parts.forEach { it.detach() }
        idle()
        assertEquals("Target 1", tile(R.id.catalogue, RemoteAction.OPEN_TARGET_1).text)
        assertEquals(View.VISIBLE, tile(R.id.control_groups, RemoteAction.OPEN_TARGET_3).visibility)
        assertTrue(activity.getString(R.string.group_macros_hint) in texts(activity.findViewById(R.id.catalogue)))
    }

    @Test fun asksAgainWhenTheGrantsChange() = use {
        usual()
        assertNull(requests.take("slots_list"))
        activity.remote.update(setOf(RemoteAction.OPEN_TARGET_1))
        answer(RemoteAction.OPEN_TARGET_1 to "Reports")
        activity.remote.update(setOf(RemoteAction.OPEN_TARGET_1))
        assertNull(requests.take("slots_list"))
    }

    @Test fun aButtonShowsTheNameOfThePcAndTheLayoutNeverHoldsIt() = use {
        usual()
        activity.pick(RemoteAction.OPEN_TARGET_1)
        activity.pick(RemoteAction.RUN_SCRIPT_1)
        assertEquals(listOf("Reports", "nightly-backup-of-the-whole-computer"),
            (0 until activity.tiles.childCount).map { (activity.tiles.getChildAt(it) as ShardButton).text.toString() })
        assertEquals(listOf("Target 1", "Script 1"), stored)

        // The editor offers the name of the PC, and keeping it is no name of the user.
        activity.editTile(1)
        assertEquals("nightly-backup-of-the-wh", field.text.toString())
        assertEquals("Open PC target 1 · Reports", option(RemoteAction.OPEN_TARGET_1)!!.text)
        assertNull("An empty slot is not offered", option(RemoteAction.OPEN_TARGET_3))
        confirm()
        assertEquals(listOf("Target 1", "Script 1"), stored)

        // The offered name follows the chosen action. A button of the same slot gets a number.
        activity.editTile(1)
        option(RemoteAction.OPEN_TARGET_1)!!.performClick()
        assertEquals("Reports", field.text.toString())
        option(RemoteAction.OPEN_NOTEPAD)!!.performClick()
        assertEquals("Notepad", field.text.toString())
        option(RemoteAction.OPEN_TARGET_1)!!.performClick()
        confirm()
        assertEquals(listOf("Target 1", "Target 1 2"), stored)
        assertEquals("Reports", (activity.tiles.getChildAt(1) as ShardButton).text)

        activity.parts.forEach { it.detach() }
        idle()
        assertEquals("Target 1", (activity.tiles.getChildAt(0) as ShardButton).text)
    }

    @Test fun anOfferedNameIsNoNameOfTheUserAfterTheConnectionIsLost() = use {
        usual()
        activity.pick(RemoteAction.OPEN_TARGET_1)
        activity.editTile(0)
        activity.parts.forEach { it.detach() }
        idle()
        confirm()
        assertEquals(listOf("Target 1"), stored)
    }

    @Test fun theNameOfTheUserComesFirst() = use {
        usual()
        activity.pick(RemoteAction.OPEN_TARGET_1)
        activity.editTile(0)
        field.setText("Monthly numbers")
        option(RemoteAction.OPEN_TARGET_2)!!.performClick()
        assertEquals("A name of the user stays", "Monthly numbers", field.text.toString())
        option(RemoteAction.OPEN_TARGET_1)!!.performClick()
        confirm()

        assertEquals("Monthly numbers", (activity.tiles.getChildAt(0) as ShardButton).text)
        assertEquals(listOf("Monthly numbers"), stored)
        activity.tap(R.id.place_control)
        assertEquals("Monthly numbers", tile(R.id.control_groups, RemoteAction.OPEN_TARGET_1).text)
        assertEquals("Target 1", tile(R.id.control_groups, RemoteAction.OPEN_TARGET_1).detail)
    }

    @Test fun aButtonOfAnEmptySlotStaysDimmedAndSaysWhy() = use {
        activity.pick(RemoteAction.RUN_MACRO_2)
        activity.remote.update(emptySet())
        usual()
        val button = activity.tiles.getChildAt(0) as ShardButton
        assertTrue(button.blocked)
        assertEquals("Nothing to allow, so no lock", ShardButton.Mark.NONE, button.mark)
        assertEquals("Macro 2, nothing on the PC", button.contentDescription)

        button.performClick()
        idle()
        assertEquals("Nothing on the PC for Macro 2\n${activity.getString(R.string.slots_none_macros)}", bar.text.toString())

        // The PC filled it since.
        activity.remote.update(setOf(RemoteAction.RUN_MACRO_2))
        answer(RemoteAction.RUN_MACRO_2 to "Start the day")
        val filled = activity.tiles.getChildAt(0) as ShardButton
        assertEquals("Start the day", filled.text)
        assertFalse(filled.blocked)
        assertNull(filled.contentDescription)
    }

    @Test fun aNameIsNeverCutInsideACharacter() {
        val slots = PcSlots {}
        val queue = SmallRequests()
        slots.attach(queue)
        val call = requireNotNull(queue.take())
        val id = Regex("\"requestId\":\"([^\"]+)\"").find(call.encode().decodeToString())!!.groupValues[1]
        val name = "a".repeat(23) + "😀b"
        requireNotNull(call.decode(("""{"version":1,"type":"slots_list_ack","requestId":"$id","status":"ok",""" +
            """"data":{"slots":[{"id":"open.slot1","name":"$name"}]}}""").toByteArray()))()
        assertEquals("a".repeat(23), slots.suggestion(RemoteAction.OPEN_TARGET_1))
    }
}
