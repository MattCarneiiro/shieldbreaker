package io.github.mattcarneiiro.shieldbreaker

import android.os.Bundle
import android.view.KeyEvent
import android.view.View
import android.view.accessibility.AccessibilityNodeInfo
import android.widget.Button
import android.widget.TextView
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w960dp-h600dp-land-xhdpi")
class LauncherTest {
    @Test
    fun freshDeckLocksBothPcTilesAndTracksLocalTaps() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            fun view(id: Int) = activity.findViewById<View>(id)
            assertTrue(view(R.id.home).isShown)
            assertFalse(view(R.id.tools).isShown)
            assertFalse(view(R.id.test_panel).isShown)
            assertFalse("Checks don't take room on the first screen", view(R.id.increment_pc).isShown)
            activity.tap(R.id.open_tools)
            for (id in listOf(R.id.increment_pc, R.id.reset_pc_counter)) {
                assertTrue(view(id).isShown)
                assertFalse(view(id).isEnabled)
                assertFalse(view(id).performClick())
                assertTrue(view(id).spoken().contains("Connect to use"))
            }
            val local = view(R.id.open_touch)
            assertEquals(Button::class.java.name, local.accessibilityClassName)
            assertTrue(local.performAccessibilityAction(AccessibilityNodeInfo.ACTION_CLICK, null))
            assertTrue(view(R.id.test_panel).isShown)
            repeat(2) { view(R.id.triangle).performClick() }
            view(R.id.back_to_deck).performClick()
            assertEquals("Touch test, Pads tested · 1/4", local.spoken())
            local.performClick()
            view(R.id.reset).performClick()
            view(R.id.back_to_deck).performClick()
            assertEquals("Touch test, Pads tested · 0/4", local.spoken())
        }
    }

    @Test
    fun toolsRestoreWithoutOpeningAConnection() {
        val saved = Bundle()
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val tools = controller.get().findViewById<View>(R.id.open_tools)
            assertTrue(tools.requestFocusFromTouch())
            assertTrue(tools.hasFocus())
            tools.dispatchKeyEvent(KeyEvent(KeyEvent.ACTION_DOWN, KeyEvent.KEYCODE_ENTER))
            tools.dispatchKeyEvent(KeyEvent(KeyEvent.ACTION_UP, KeyEvent.KEYCODE_ENTER))
            assertTrue(controller.get().findViewById<View>(R.id.tools).isShown)
            controller.saveInstanceState(saved)
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(saved).use { controller ->
            val activity = controller.get()
            assertTrue(activity.findViewById<View>(R.id.pair).isShown)
            assertEquals("Disconnected", activity.findViewById<TextView>(R.id.connection).text)
            activity.findViewById<View>(R.id.back_to_deck).performClick()
            assertTrue(activity.findViewById<View>(R.id.home).isShown)
            assertFalse(activity.findViewById<View>(R.id.increment_pc).isEnabled)
        }
    }

    @Test
    @Config(sdk = [24])
    @Suppress("DEPRECATION")
    fun legacyBackReturnsFromEveryScreen() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            activity.tap(R.id.open_touch)
            activity.onBackPressed()
            assertTrue(activity.findViewById<View>(R.id.tools).isShown)
            activity.onBackPressed()
            assertTrue(activity.findViewById<View>(R.id.home).isShown)
            activity.tap(R.id.open_tools)
            assertFalse(activity.findViewById<View>(R.id.home).isShown)
            activity.onBackPressed()
            assertTrue(activity.findViewById<View>(R.id.home).isShown)
            assertFalse(activity.isFinishing)
        }
    }

    @Test
    fun navigationPreservesFeedbackAndDoesNotSendAnotherAction() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val panel = RemotePanel(activity)
            val actions = RemoteActions()
            panel.attach(actions)
            val counter = activity.findViewById<View>(R.id.increment_pc)
            assertTrue(counter.performClick())
            assertFalse(counter.performClick())
            activity.findViewById<View>(R.id.open_touch).performClick()
            panel.complete(requireNotNull(actions.processNext(0) {
                ProbeReply(feedback = ActionFeedback(ActionStatus.EXECUTED, 3))
            }))
            activity.findViewById<View>(R.id.back_to_deck).performClick()
            assertTrue(activity.findViewById<TextView>(R.id.action_result).text.startsWith("PC counter · 3"))
            assertNull(actions.processNext(0) { error("Unexpected action") })
            panel.detach()
            assertFalse(counter.performClick())
        }
    }

}
