package io.github.mattcarneiiro.shieldbreaker

import android.os.Bundle
import android.view.View
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.TextView
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class MainActivityTest {
    @Test
    fun stoppingTheActivityEndsTheSessionAndIgnoresLateUpdates() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val connect = activity.findViewById<TextView>(R.id.wifi)
            connect.performClick()
            val dialog = org.robolectric.shadows.ShadowAlertDialog.getLatestAlertDialog()
            dialog.findViewById<View>(R.id.use_usb).performClick()
            dialog.getButton(android.app.AlertDialog.BUTTON_POSITIVE).performClick()
            assertEquals("Disconnect", connect.text.toString())
            controller.pause().stop()
            org.robolectric.Shadows.shadowOf(android.os.Looper.getMainLooper()).idle()
            assertEquals("Connect", connect.text.toString())
            assertTrue(activity.findViewById<View>(R.id.verify).isEnabled)
            assertEquals("Disconnected", activity.findViewById<TextView>(R.id.connection).text)
        }
    }

    @Test
    fun usbSelectionHidesTheAddressAndManualDisconnectRestoresControls() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val connect = activity.findViewById<TextView>(R.id.wifi)
            connect.performClick()
            val dialog = org.robolectric.shadows.ShadowAlertDialog.getLatestAlertDialog()
            dialog.findViewById<View>(R.id.use_usb).performClick()
            assertEquals(View.GONE, dialog.findViewById<View>(android.R.id.edit).visibility)
            dialog.getButton(android.app.AlertDialog.BUTTON_POSITIVE).performClick()
            assertEquals("Disconnect", connect.text.toString())
            assertFalse(activity.findViewById<View>(R.id.verify).isEnabled)
            connect.performClick()
            assertEquals("Connect", connect.text.toString())
            assertTrue(activity.findViewById<View>(R.id.verify).isEnabled)
            assertEquals("Disconnected", activity.findViewById<TextView>(R.id.connection).text)
        }
    }

    @Test
    fun refusesLoopbackInWifiDialogWithoutStartingAProbe() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            activity.findViewById<View>(R.id.wifi).performClick()
            val dialog = org.robolectric.shadows.ShadowAlertDialog.getLatestAlertDialog()
            val input = dialog.findViewById<android.widget.EditText>(android.R.id.edit)
            input.setText("127.0.0.1")
            dialog.getButton(android.app.AlertDialog.BUTTON_POSITIVE).performClick()
            assertTrue(dialog.isShowing)
            assertEquals(activity.getString(R.string.wifi_invalid), input.error.toString())
            assertEquals("Disconnected", activity.findViewById<TextView>(R.id.connection).text)
            dialog.dismiss()
        }
    }

    @Test
    fun startsDisconnectedAndCountsEachPadOnce() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val reset = activity.findViewById<View>(R.id.reset)
            val pad = activity.findViewById<PadButton>(R.id.triangle)
            assertFalse(reset.isEnabled)
            assertEquals("Disconnected", activity.findViewById<TextView>(R.id.connection).text)
            assertEquals("Triangle pad, untested", pad.contentDescription)
            repeat(3) { pad.performClick() }
            assertEquals(1, activity.findViewById<ProgressBar>(R.id.progress).progress)
            assertEquals("Triangle pad, tested", pad.contentDescription)
            assertTrue(reset.isEnabled)
        }
    }

    @Test
    fun completionAndResetStayLocal() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val pads = Pad.entries.map { activity.findViewById<PadButton>(it.viewId) }
            val label = activity.findViewById<TextView>(R.id.progress_label)
            pads.forEach { it.performClick() }
            assertTrue(pads.all { it.isActivated })
            assertEquals("All pads tested", label.text)
            assertEquals("Disconnected", activity.findViewById<TextView>(R.id.connection).text)
            activity.findViewById<View>(R.id.reset).performClick()
            assertTrue(pads.none { it.isActivated })
            assertEquals("Pads tested · 0/4", label.text)
        }
    }

    @Test
    fun rotatingToLandscapeRetainsTheExactSelection() {
        val saved = Bundle()
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val panel = controller.get().findViewById<LinearLayout>(R.id.test_panel)
            assertEquals(LinearLayout.VERTICAL, panel.orientation)
            controller.get().findViewById<View>(R.id.square).performClick()
            controller.saveInstanceState(saved)
        }
        RuntimeEnvironment.setQualifiers("w960dp-h600dp-land-xhdpi")
        Robolectric.buildActivity(MainActivity::class.java).setup(saved).use { controller ->
            val rotated = controller.get()
            assertEquals(LinearLayout.HORIZONTAL, rotated.findViewById<LinearLayout>(R.id.test_panel).orientation)
            assertTrue(rotated.findViewById<View>(R.id.square).isActivated)
            assertFalse(rotated.findViewById<View>(R.id.triangle).isActivated)
            assertEquals("Pads tested · 1/4", rotated.findViewById<TextView>(R.id.progress_label).text)
        }
    }
}
