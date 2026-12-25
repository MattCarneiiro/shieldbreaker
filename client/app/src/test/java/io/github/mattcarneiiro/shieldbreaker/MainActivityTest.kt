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
    fun remoteControlsAreIndependentOfLocalPadsAndNeverReplayAnUncertainTap() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val panel = RemotePanel(activity)
            val add = activity.findViewById<View>(R.id.increment_pc)
            val reset = activity.findViewById<View>(R.id.reset_pc_counter)
            val result = activity.findViewById<TextView>(R.id.action_result)
            assertFalse(add.isEnabled)
            val actions = RemoteActions()
            panel.attach(actions)
            activity.findViewById<View>(R.id.open_touch).performClick()
            activity.findViewById<View>(R.id.triangle).performClick()
            activity.findViewById<View>(R.id.back_to_deck).performClick()
            assertTrue(add.performClick())
            assertTrue(result.text.startsWith("Waiting"))
            assertFalse(reset.isEnabled)
            val status = actions.processNext(0) {
                assertTrue(it.encode().decodeToString().contains("counter.increment"))
                ProbeReply(feedback = ActionFeedback(ActionStatus.DENIED))
            }
            panel.complete(requireNotNull(status))
            assertTrue(result.text.startsWith("Blocked"))
            assertTrue(result.text.contains("action.allow counter.increment"))
            assertTrue(reset.performClick())
            panel.complete(requireNotNull(actions.processNext(0) {
                assertTrue(it.encode().decodeToString().contains("counter.reset"))
                ProbeReply(feedback = ActionFeedback(ActionStatus.EXECUTED, 0))
            }))
            assertTrue(result.text.startsWith("PC counter · 0"))
            assertEquals(1, activity.findViewById<ProgressBar>(R.id.progress).progress)
            add.performClick()
            assertFalse(result.text.contains("PC counter · 0"))
            actions.close()
            panel.detach()
            assertFalse(add.isEnabled)
            panel.attach(RemoteActions())
            assertTrue(result.text.startsWith("Result unknown"))
            assertEquals(RemoteAction.INCREMENT, panel.unresolvedAction)
            val restored = RemotePanel(activity, panel.unresolvedAction)
            assertTrue(result.text.startsWith("Result unknown"))
            val fresh = RemoteActions()
            restored.attach(fresh)
            assertEquals(null, fresh.processNext(0) { error("Unexpected retry") })
            assertTrue(add.performClick())
            restored.complete(ActionFeedback(ActionStatus.EXECUTED, 42))
            assertTrue(result.text.startsWith("PC counter · 42"))
            assertEquals(null, restored.unresolvedAction)
        }
    }

    @Test
    fun warningsAndUptimeNeverReplaceEachOther() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val result = activity.findViewById<TextView>(R.id.action_result)
            val indicator = ConnectionIndicator(activity.findViewById(R.id.connection), activity.findViewById(R.id.check_result))
            for ((status, title) in listOf(ActionStatus.DUPLICATE to "Duplicate", ActionStatus.LIMIT to "Action limit")) {
                val panel = RemotePanel(activity)
                panel.attach(RemoteActions())
                activity.findViewById<View>(R.id.increment_pc).performClick()
                panel.complete(ActionFeedback(status))
                indicator.snapshot(HostSnapshot(Transport.USB, 75))
                assertTrue(result.text.startsWith(title))
                assertFalse(result.text.contains("PC counter ·"))
                assertEquals(View.ACCESSIBILITY_LIVE_REGION_POLITE, result.accessibilityLiveRegion)
                panel.detach()
                assertEquals(View.GONE, result.visibility)
            }
        }
    }

    @Test
    fun uptimeBelongsOnlyToTheCurrentLiveSession() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val header = activity.findViewById<TextView>(R.id.connection)
            val result = activity.findViewById<TextView>(R.id.check_result)
            val indicator = ConnectionIndicator(header, result)
            for (state in listOf(ReconnectSession.State.RETRYING, ReconnectSession.State.REJECTED,
                ReconnectSession.State.INVALID_REPLY)) {
                indicator.session(ReconnectSession.State.CONNECTED, R.string.usb)
                indicator.snapshot(HostSnapshot(Transport.USB, 90061))
                assertEquals("Host uptime · 1d 1h 1m 1s", result.text)
                assertEquals("USB · Connected", header.text)
                assertEquals(View.ACCESSIBILITY_LIVE_REGION_NONE, result.accessibilityLiveRegion)
                indicator.session(state, R.string.usb)
                assertEquals(View.INVISIBLE, result.visibility)
                assertEquals("", result.text)
            }
            assertEquals("USB · Invalid reply", header.text)
            indicator.session(ReconnectSession.State.CONNECTED, R.string.wifi)
            indicator.snapshot(HostSnapshot(Transport.WIFI, 0))
            assertEquals("Host uptime · 0d 0h 0m 0s", result.text)
            controller.pause().stop()
            assertEquals("", result.text)
            assertEquals("Disconnected", header.text)
        }
    }

    @Test
    fun oneShotResultsNeverBecomeLiveSessionState() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val header = activity.findViewById<TextView>(R.id.connection)
            val result = activity.findViewById<TextView>(R.id.check_result)
            val indicator = ConnectionIndicator(header, result)
            for (label in listOf("Verified", "Wi-Fi verified", "No USB reply", "Device 1")) {
                indicator.check(label, R.color.secondary)
                assertEquals("Disconnected", header.text)
                assertEquals(View.VISIBLE, result.visibility)
                assertEquals(label, result.text)
            }
            indicator.session(ReconnectSession.State.CONNECTING, R.string.usb)
            assertEquals("USB · Connecting…", header.text)
            assertEquals(View.INVISIBLE, result.visibility)
            assertEquals("", result.text)
            indicator.check("Verified", R.color.lime)
            controller.pause().stop()
            assertEquals(View.INVISIBLE, result.visibility)
            assertEquals("", result.text)
            assertEquals("Disconnected", header.text)
        }
    }

    @Test
    fun sessionLabelsIncludeTransportDuringLossRecoveryAndRejection() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val header = activity.findViewById<TextView>(R.id.connection)
            val indicator = ConnectionIndicator(header, activity.findViewById(R.id.check_result))
            for ((transport, name) in listOf(R.string.usb to "USB", R.string.wifi to "Wi-Fi")) {
                for ((state, label) in listOf(
                    ReconnectSession.State.CONNECTING to "Connecting…",
                    ReconnectSession.State.CONNECTED to "Connected",
                    ReconnectSession.State.RETRYING to "Reconnecting…",
                    ReconnectSession.State.CONNECTED to "Connected",
                    ReconnectSession.State.REJECTED to "Check pairing"
                )) {
                    indicator.session(state, transport)
                    assertEquals("$name · $label", header.text)
                }
                indicator.reset()
                assertEquals("Disconnected", header.text)
            }
        }
    }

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
    fun repeatedClicksAdvanceThePadButOnlyCountOnceTowardProgress() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val reset = activity.findViewById<View>(R.id.reset)
            activity.findViewById<View>(R.id.open_touch).performClick()
            val pad = activity.findViewById<PadButton>(R.id.triangle)
            assertFalse(reset.isEnabled)
            assertEquals("Disconnected", activity.findViewById<TextView>(R.id.connection).text)
            assertEquals("Triangle pad, 0 taps", pad.contentDescription)
            repeat(3) { pad.performClick() }
            assertEquals(1, activity.findViewById<ProgressBar>(R.id.progress).progress)
            assertEquals("Triangle pad, 3 taps", pad.contentDescription)
            assertEquals("Circle pad, 0 taps", activity.findViewById<PadButton>(R.id.circle).contentDescription)
            assertTrue(reset.isEnabled)
        }
    }

    @Test
    fun completionAndResetStayLocal() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            activity.findViewById<View>(R.id.open_touch).performClick()
            val pads = Pad.entries.map { activity.findViewById<PadButton>(it.viewId) }
            val label = activity.findViewById<TextView>(R.id.progress_label)
            pads.forEach { it.performClick() }
            assertTrue(pads.all { it.isActivated })
            assertEquals("All pads tested", label.text)
            pads.first().performClick()
            assertEquals("Triangle pad, 2 taps", pads.first().contentDescription)
            assertEquals("All pads tested", label.text)
            assertEquals("Disconnected", activity.findViewById<TextView>(R.id.connection).text)
            activity.findViewById<View>(R.id.reset).performClick()
            assertTrue(pads.none { it.isActivated })
            assertTrue(pads.all { it.contentDescription.endsWith("0 taps") })
            assertEquals("Pads tested · 0/4", label.text)
        }
    }

    @Test
    fun rotatingToLandscapeRetainsTheExactSelection() {
        val saved = Bundle()
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val panel = controller.get().findViewById<LinearLayout>(R.id.test_panel)
            controller.get().findViewById<View>(R.id.open_touch).performClick()
            assertEquals(LinearLayout.VERTICAL, panel.orientation)
            repeat(3) { controller.get().findViewById<View>(R.id.square).performClick() }
            controller.saveInstanceState(saved)
        }
        RuntimeEnvironment.setQualifiers("w960dp-h600dp-land-xhdpi")
        Robolectric.buildActivity(MainActivity::class.java).setup(saved).use { controller ->
            val rotated = controller.get()
            assertEquals(View.VISIBLE, rotated.findViewById<View>(R.id.test_panel).visibility)
            assertEquals(LinearLayout.HORIZONTAL, rotated.findViewById<LinearLayout>(R.id.test_panel).orientation)
            assertTrue(rotated.findViewById<View>(R.id.square).isActivated)
            assertEquals("Square pad, 3 taps", rotated.findViewById<View>(R.id.square).contentDescription)
            assertFalse(rotated.findViewById<View>(R.id.triangle).isActivated)
            assertEquals("Pads tested · 1/4", rotated.findViewById<TextView>(R.id.progress_label).text)
        }
    }
}
