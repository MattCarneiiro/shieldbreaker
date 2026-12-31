package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.view.View
import android.view.ViewGroup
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

/** The keys for the PC on the Control screen. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class PcKeysTest {
    private val actions = RemoteActions()
    private lateinit var activity: MainActivity

    private fun use(test: () -> Unit) = Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
        activity = controller.get()
        activity.remote.attach(actions)
        activity.tap(R.id.place_control)
        ShadowAlertDialog.reset()
        test()
    }

    private fun idle() = shadowOf(Looper.getMainLooper()).idle()

    private fun tile(action: RemoteAction) =
        activity.findViewById<View>(R.id.control_groups).findViewWithTag<ShardButton>(action)

    private fun press(action: RemoteAction) {
        tile(action).performClick()
        idle()
    }

    /** What the PC gets next, and the answer that it gives. */
    private fun answer(status: ActionStatus = ActionStatus.EXECUTED): String? {
        var sent: String? = null
        val result = actions.processNext(0) {
            sent = Regex("\"actionId\":\"([^\"]+)\"").find(it.encode().decodeToString())?.groupValues?.get(1)
            ProbeReply(feedback = ActionFeedback(status))
        }
        result?.let(activity.remote::complete)
        idle()
        return sent
    }

    private val feedback get() = activity.findViewById<TextView>(R.id.action_result).text.toString()

    private val asked get() = ShadowAlertDialog.getLatestAlertDialog() as AlertDialog?

    private fun AlertDialog.press(which: Int) {
        getButton(which).performClick()
        idle()
    }

    @Test fun thisPcIsAGroupOfControlWithTwoFullRows() = use {
        val grid = tile(RemoteAction.PC_LOCK).parent as ShardGrid
        assertEquals(3, grid.columns)
        assertEquals(listOf("Lock", "Desktop", "Task view", "Screenshot", "Sleep"),
            (0 until grid.childCount).map { (grid.getChildAt(it) as ShardButton).text.toString() })
        assertTrue(grid.fills)
        val groups = activity.findViewById<ViewGroup>(R.id.control_groups)
        val title = (groups.getChildAt(groups.indexOfChild(grid) - 1) as ViewGroup).getChildAt(0) as TextView
        assertEquals("This PC", title.text.toString())
    }

    @Test fun theyAreActionsOfTheCatalogueSoAPageCanHaveThem() {
        val pc = ActionLook.catalogue.getValue(ActionGroup.PC)
        assertEquals(listOf("pc.lock", "pc.desktop", "pc.taskview", "pc.screenshot", "pc.sleep"),
            pc.map { it.id })
        assertTrue(pc.all { it.feedbackKind == ActionFeedbackKind.PC })
    }

    @Test fun aPieceSendsItsActionAndTheBarSaysWhatHappened() = use {
        press(RemoteAction.PC_LOCK)
        assertEquals("pc.lock", answer())
        assertTrue(feedback, feedback.startsWith("The PC is locked"))
        press(RemoteAction.PC_SCREENSHOT)
        assertEquals("pc.screenshot", answer())
        assertTrue(feedback, "Pictures" in feedback)
        assertNull("No question for these", asked)
    }

    @Test fun aShortcutThatFailsSaysWhatToDo() = use {
        press(RemoteAction.PC_DESKTOP)
        answer(ActionStatus.FAILED)
        assertTrue(feedback, feedback.startsWith("The PC did not do it · Show the PC desktop"))
        assertTrue(feedback, "Unlock the PC" in feedback)
    }

    @Test fun sleepAsksFirstAndCancelSendsNothing() = use {
        press(RemoteAction.PC_SLEEP)
        val dialog = requireNotNull(asked)
        assertTrue(dialog.isShowing)
        assertEquals("The connection drops and the PC has to be woken at the PC itself.",
            dialog.findViewById<TextView>(android.R.id.message)!!.text.toString())
        assertNull(answer())
        dialog.press(AlertDialog.BUTTON_NEGATIVE)
        assertNull(answer())

        press(RemoteAction.PC_SLEEP)
        requireNotNull(asked).press(AlertDialog.BUTTON_POSITIVE)
        assertEquals("pc.sleep", answer())
        assertTrue(feedback, feedback.startsWith("The PC is going to sleep"))
    }

    @Test fun aLockedSleepExplainsItselfAndNeverGoesOutUnasked() = use {
        activity.remote.update(setOf(RemoteAction.PC_LOCK))
        press(RemoteAction.PC_SLEEP)
        assertNull(asked)
        assertNull(answer())
        assertTrue(feedback, "Allow pc.sleep" in feedback)
    }

    @Test fun theQuestionGoesWithTheConnection() = use {
        press(RemoteAction.PC_SLEEP)
        val dialog = requireNotNull(asked)
        activity.remote.detach()
        idle()
        assertFalse(dialog.isShowing)
        assertNull(answer())
    }

    @Test fun sleepOnAPageOfTheUserAsksToo() = use {
        activity.pick(RemoteAction.PC_SLEEP)
        ShadowAlertDialog.reset()
        activity.tiles.getChildAt(0).performClick()
        idle()
        assertTrue(requireNotNull(asked).isShowing)
        assertNull(answer())
    }

    @Test fun theRequestMatchesTheContract() {
        fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
        val id = UUID.fromString("5e2c7d10-9a46-4f83-86bd-3c1a0f74e9b2")
        val lock = ProbeRequest(id, action = RemoteAction.PC_LOCK)
        assertEquals(fixture("execute_pc").filterNot(Char::isWhitespace), lock.encode().decodeToString())
        assertEquals(ActionStatus.EXECUTED, lock.decode(fixture("execute_pc_ack").toByteArray())?.feedback?.status)
        assertNull(ProbeRequest(id, action = RemoteAction.PC_SLEEP).decode(fixture("execute_pc_ack").toByteArray()))
    }
}
