package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Bundle
import android.os.Looper
import android.view.View
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import java.time.Duration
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
class DeckWidgetTest {
    @Test fun widgetsAreUniquePerCustomPageAndSurviveRecreation() {
        val pages = DeckPages(null, "Home")
        assertTrue(pages.availableWidgets.isEmpty())
        assertFalse(pages.addWidget(DeckWidget.CLOCK))
        pages.create("Work")
        val work = pages.selected
        assertTrue(pages.addWidget(DeckWidget.UPTIME))
        assertTrue(pages.addWidget(DeckWidget.CLOCK))
        assertFalse(pages.addWidget(DeckWidget.CLOCK))
        assertEquals(listOf(DeckWidget.CONNECTION), pages.availableWidgets)
        pages.create("Play")
        assertTrue(pages.widgets.isEmpty())
        pages.select(work)
        val saved = pages.save()
        saved.getBundle("widgets")!!.putStringArrayList(work.id, arrayListOf("uptime", "weather", "uptime", "clock"))
        val restored = DeckPages(saved, "Home")
        assertEquals(listOf(DeckWidget.UPTIME, DeckWidget.CLOCK), restored.widgets)
        restored.removeWidget(DeckWidget.UPTIME)
        assertEquals(listOf(DeckWidget.CLOCK), restored.widgets)
        restored.deleteSelected()
        restored.create("Work")
        assertTrue(restored.widgets.isEmpty())
    }

    @Test fun panelMirrorsTheLiveStatusAndKeepsTheClockTicking() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            var clockMillis = 1_798_200_000_000L
            val panel = WidgetPanel(LinearLayout(activity), { clockMillis }) { }
            panel.render(DeckWidget.entries)
            assertEquals("Disconnected", panel.valueOf(DeckWidget.CONNECTION))
            assertEquals("Not connected", panel.valueOf(DeckWidget.UPTIME))
            val indicator = ConnectionIndicator(TextView(activity), TextView(activity))
            indicator.onChange = panel::update
            indicator.session(ReconnectSession.State.CONNECTED, R.string.usb)
            indicator.snapshot(HostSnapshot(Transport.USB, 90061))
            assertEquals("USB · Connected", panel.valueOf(DeckWidget.CONNECTION))
            assertEquals("1d 1h 1m 1s", panel.valueOf(DeckWidget.UPTIME))
            indicator.session(ReconnectSession.State.RETRYING, R.string.usb)
            assertEquals("Not connected", panel.valueOf(DeckWidget.UPTIME))
            indicator.reset()
            assertEquals("Disconnected", panel.valueOf(DeckWidget.CONNECTION))

            panel.start()
            val clock = panel.valueOf(DeckWidget.CLOCK).toString()
            assertTrue(clock.contains("\n"))
            clockMillis += 120_000
            shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMinutes(2))
            val later = panel.valueOf(DeckWidget.CLOCK).toString()
            assertNotEquals("The minute tick refreshes the time", clock, later)
            panel.stop()
            clockMillis += 120_000
            shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMinutes(2))
            assertEquals("A stopped panel no longer ticks", later, panel.valueOf(DeckWidget.CLOCK).toString())
        }
    }

    @Test fun addAndRemoveWidgetsFromThePageWithoutSendingActions() {
        val saved = Bundle()
        fun dialog() = ShadowAlertDialog.getLatestAlertDialog()
        fun idle() = shadowOf(Looper.getMainLooper()).idle()
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val panel = activity.findViewById<LinearLayout>(R.id.custom_controls)
            val cards = activity.findViewById<LinearLayout>(R.id.widget_controls)
            assertNull(panel.findViewWithTag<View>("add_widget"))
            activity.findViewById<View>(R.id.pages).performClick()
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            idle()
            dialog().findViewById<EditText>(R.id.page_input).setText("Status")
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()

            repeat(3) {
                panel.findViewWithTag<View>("add_widget").performClick()
                idle()
                assertEquals(3 - it, dialog().listView.adapter.count)
                shadowOf(dialog()).clickOnItem(0)
                idle()
            }
            assertEquals(3, cards.childCount)
            assertNull("All types are on the page", panel.findViewWithTag<View>("add_widget"))
            assertTrue(panel.findViewWithTag<View>("add_button").isFocused)
            assertFalse(activity.findViewById<View>(R.id.empty_page).isShown)
            assertTrue(cards.findViewWithTag<View>(WidgetPanel.removeTag(DeckWidget.CONNECTION)).isShown)
            controller.saveInstanceState(saved)
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(saved).use { controller ->
            val activity = controller.get()
            val panel = activity.findViewById<LinearLayout>(R.id.custom_controls)
            val cards = activity.findViewById<LinearLayout>(R.id.widget_controls)
            assertEquals(3, cards.childCount)
            val remove = cards.findViewWithTag<View>(WidgetPanel.removeTag(DeckWidget.CLOCK))
            assertEquals("Remove Clock widget", remove.contentDescription)
            remove.performClick()
            idle()
            dialog().getButton(AlertDialog.BUTTON_NEGATIVE).performClick()
            idle()
            assertEquals(3, cards.childCount)
            remove.performClick()
            idle()
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            idle()
            assertEquals(2, cards.childCount)
            assertTrue(panel.findViewWithTag<View>("add_widget").isFocused)
            assertNull(cards.findViewWithTag<View>(WidgetPanel.removeTag(DeckWidget.CLOCK)))
            activity.findViewById<View>(R.id.pages).performClick()
            shadowOf(dialog()).clickOnItem(0)
            idle()
            assertFalse("Home shows no widgets", cards.isShown)
        }
    }
}
