package io.github.mattcarneiiro.shieldbreaker

import android.os.Bundle
import android.os.Looper
import android.view.View
import android.widget.Button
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
@Config(sdk = [24, 35])
class DeckThemeTest {
    @Test fun selectorRecolorsTheExistingPageAndRestoresFromSavedState() {
        val pages = DeckPages(null, "Home").apply {
            create("Work")
            addWidget(DeckWidget.CONNECTION)
            saveButton(null, "Run", RemoteAction.INCREMENT)
        }
        val initial = Bundle().apply { putBundle("pages", pages.save()) }
        val saved = Bundle()
        Robolectric.buildActivity(MainActivity::class.java).setup(initial).use { controller ->
            val activity = controller.get()
            val title = activity.findViewById<TextView>(R.id.deck_title)
            val widgets = activity.findViewById<LinearLayout>(R.id.widget_controls)
            val card = widgets.getChildAt(0)
            val remove = card.findViewWithTag<TextView>(WidgetPanel.removeTag(DeckWidget.CONNECTION))
            val add = activity.findViewById<LinearLayout>(R.id.custom_controls)
                .findViewWithTag<Button>("add_button")
            assertEquals(activity.getColor(R.color.lime), remove.currentTextColor)
            assertEquals(activity.getColor(R.color.divider), add.backgroundTintList?.defaultColor)
            val run = (activity.findViewById<LinearLayout>(R.id.custom_controls).getChildAt(0) as LinearLayout)
                .getChildAt(0) as Button
            assertEquals(run.textColors, run.compoundDrawableTintList)
            select(activity, 1)
            assertEquals("Lock marks follow the new label color", run.textColors, run.compoundDrawableTintList)
            assertEquals("Work", title.text)
            assertSame(card, widgets.getChildAt(0))
            assertEquals(activity.getColor(R.color.contrast_accent), remove.currentTextColor)
            assertEquals(activity.getColor(R.color.contrast_accent), add.backgroundTintList?.defaultColor)
            controller.saveInstanceState(saved)
            select(activity, 0)
            assertEquals(activity.getColor(R.color.lime), remove.currentTextColor)
            assertEquals(activity.getColor(R.color.divider), add.backgroundTintList?.defaultColor)
            assertEquals(activity.getColor(R.color.primary), add.textColors.defaultColor)
            select(activity, 1)
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(saved).use { controller ->
            val activity = controller.get()
            assertEquals("Work", activity.findViewById<TextView>(R.id.deck_title).text)
            assertEquals(activity.getColor(R.color.contrast_accent),
                activity.findViewById<TextView>(R.id.choose_theme).currentTextColor)
        }
    }

    @Test fun changingPaletteKeepsPendingActionAndConnectionStatus() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val panel = RemotePanel(activity)
            val indicator = ConnectionIndicator(TextView(activity), TextView(activity))
            val queue = RemoteActions()
            panel.attach(queue)
            val tile = activity.findViewById<View>(R.id.increment_pc)
            tile.performClick()
            indicator.session(ReconnectSession.State.CONNECTED, R.string.usb)
            indicator.snapshot(HostSnapshot(Transport.USB, 25))
            panel.applyTheme(DeckTheme.HIGH_CONTRAST)
            indicator.applyTheme(DeckTheme.HIGH_CONTRAST)
            assertEquals(25L, indicator.status.uptimeSeconds)
            assertEquals(RemoteAction.INCREMENT, panel.unresolvedAction)
            assertFalse(tile.isEnabled)
            panel.complete(requireNotNull(queue.processNext(0) {
                ProbeReply(feedback = ActionFeedback(ActionStatus.EXECUTED, 1))
            }))
            assertTrue(tile.isEnabled)
            val feedback = activity.findViewById<TextView>(R.id.action_result)
            assertTrue(feedback.text.startsWith("PC counter · 1"))
            assertNull(queue.processNext(0) { error("Theme change sent a second action") })
        }
    }

    private fun select(activity: MainActivity, index: Int) {
        activity.findViewById<View>(R.id.choose_theme).performClick()
        shadowOf(ShadowAlertDialog.getLatestAlertDialog()).clickOnItem(index)
        shadowOf(Looper.getMainLooper()).idle()
    }
}
