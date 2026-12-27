package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Bundle
import android.os.Looper
import android.view.View
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24])
class DeckButtonTest {
    @Test fun buttonsBelongToTheirPageAndSurviveRecreation() {
        val pages = DeckPages(Bundle(), "Home")
        assertFalse(pages.saveButton(null, "Run", RemoteAction.RESET))
        pages.create("Work")
        val work = pages.selected
        assertFalse(pages.saveButton(null, " ", RemoteAction.INCREMENT))
        pages.saveButton(null, "Count", RemoteAction.INCREMENT)
        pages.saveButton(0, " Clear ", RemoteAction.RESET)
        pages.rename("Desk")
        pages.create("Play")
        assertTrue(pages.buttons.isEmpty())
        pages.select(work)
        val restored = DeckPages(pages.save(), "Home")
        assertEquals(listOf(DeckButton("Clear", RemoteAction.RESET)), restored.buttons)
        restored.removeButton(0)
        assertTrue(restored.buttons.isEmpty())
        restored.saveButton(null, "Temp", RemoteAction.INCREMENT)
        restored.deleteSelected()
        restored.create("Desk")
        assertTrue(restored.buttons.isEmpty())
    }

    @Test fun namesAreShortAndUniqueOnTheirPage() {
        val pages = DeckPages(null, "Home")
        pages.create("Work")
        val limit = "x".repeat(DeckPages.MAX_BUTTON_NAME)
        assertTrue(pages.saveButton(null, " $limit ", RemoteAction.INCREMENT))
        assertFalse(pages.saveButton(null, limit + "y", RemoteAction.INCREMENT))
        assertTrue(pages.saveButton(null, "Count", RemoteAction.INCREMENT))
        assertFalse(pages.saveButton(null, " COUNT ", RemoteAction.RESET))
        assertTrue(pages.saveButton(1, "count", RemoteAction.RESET))
        assertFalse(pages.saveButton(0, "Count", RemoteAction.RESET))
        assertFalse(pages.saveButton(5, "Other", RemoteAction.RESET))
        pages.removeButton(5)
        pages.create("Play")
        assertTrue(pages.saveButton(null, "Count", RemoteAction.INCREMENT))
        assertEquals(listOf(limit, "count"), DeckPages(pages.save().apply {
            putString("selected", pages.pages[1].id)
        }, "Home").buttons.map { it.name })
    }

    @Test fun editorKeepsFocusSendsNothingAndRestoresAfterRotation() {
        val saved = Bundle()
        fun dialog() = ShadowAlertDialog.getLatestAlertDialog()
        fun idle() = shadowOf(Looper.getMainLooper()).idle()
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val panel = activity.findViewById<LinearLayout>(R.id.custom_controls)
            activity.findViewById<View>(R.id.pages).performClick()
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            idle()
            dialog().findViewById<EditText>(R.id.page_input).setText("Desk")
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()

            panel.findViewWithTag<View>("add_button").performClick()
            idle()
            val editor = dialog()
            editor.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            assertTrue(editor.isShowing)
            editor.findViewById<EditText>(R.id.button_input).setText("Count")
            editor.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            assertFalse(editor.isShowing)
            assertTrue(panel.findViewWithTag<View>("add_button").isFocused)
            val run = (panel.getChildAt(0) as LinearLayout).getChildAt(0) as Button
            assertEquals("Count", run.text)
            assertFalse("Offline buttons stay locked", run.isEnabled)
            assertFalse(activity.findViewById<View>(R.id.empty_page).isShown)

            panel.findViewWithTag<View>("edit_0").performClick()
            idle()
            dialog().findViewById<EditText>(R.id.button_input).setText("Clear")
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            assertTrue(panel.findViewWithTag<View>("edit_0").isFocused)
            controller.saveInstanceState(saved)
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(saved).use { controller ->
            val activity = controller.get()
            val panel = activity.findViewById<LinearLayout>(R.id.custom_controls)
            assertEquals("Desk", activity.findViewById<TextView>(R.id.deck_title).text)
            assertEquals("Clear", ((panel.getChildAt(0) as LinearLayout).getChildAt(0) as Button).text)
            panel.findViewWithTag<View>("edit_0").performClick()
            idle()
            dialog().getButton(AlertDialog.BUTTON_NEUTRAL).performClick()
            idle()
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            idle()
            assertNull(panel.findViewWithTag<View>("edit_0"))
            assertTrue(panel.findViewWithTag<View>("add_button").isFocused)
            assertTrue(activity.findViewById<View>(R.id.empty_page).isShown)
        }
    }

    @Test fun bindingControlsNeverSubmitsAndOneTapQueuesOneAction() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val panel = RemotePanel(controller.get())
            val control = Button(controller.get())
            val queue = RemoteActions()
            panel.bindCustom(listOf(control to RemoteAction.INCREMENT))
            assertFalse(control.isEnabled)
            panel.attach(queue)
            panel.bindCustom(listOf(control to RemoteAction.RESET))
            assertNull(queue.processNext(0) { error("Editing sent an action") })
            control.performClick()
            assertFalse(control.isEnabled)
            control.performClick()
            val reply = queue.processNext(0) { request ->
                assertEquals(RemoteAction.RESET, request.action)
                ProbeReply(feedback = ActionFeedback(ActionStatus.EXECUTED, 0))
            }
            panel.complete(requireNotNull(reply))
            assertTrue(control.isEnabled)
            assertNull(queue.processNext(0) { error("Duplicate action") })
            panel.detach()
            assertFalse(control.isEnabled)
        }
    }
}
