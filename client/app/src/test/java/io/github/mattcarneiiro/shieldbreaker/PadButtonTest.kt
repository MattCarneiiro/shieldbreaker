package io.github.mattcarneiiro.shieldbreaker

import android.os.Looper
import android.os.SystemClock
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.ViewConfiguration
import android.view.accessibility.AccessibilityNodeInfo
import android.widget.Button
import java.util.concurrent.TimeUnit
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class PadButtonTest {
    private fun withButton(test: (PadButton) -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            controller.get().findViewById<LauncherTile>(R.id.open_touch).performClick()
            val button = controller.get().findViewById<PadButton>(R.id.triangle)
            test(button)
        }
    }

    private fun PadButton.touch(start: Long, action: Int, x: Float = 100f) {
        val event = MotionEvent.obtain(start, SystemClock.uptimeMillis(), action, x, 100f, 0)
        try { dispatchTouchEvent(event) } finally { event.recycle() }
        shadowOf(Looper.getMainLooper()).idle()
    }

    @Test
    @Config(qualifiers = "pt-rBR-w600dp-h960dp-port-xhdpi")
    fun defaultEnglishLabelsStayConsistentOnTheTabletsLocale() = withButton { button ->
        assertEquals("Triangle pad, 0 taps", button.contentDescription)
        button.performClick()
        assertEquals("Triangle pad, 1 tap", button.contentDescription)
        button.performClick()
        assertEquals("Triangle pad, 2 taps", button.contentDescription)
    }

    @Test
    fun holdingDoesNotRepeatAndReleaseCountsOnce() = withButton { button ->
        val start = SystemClock.uptimeMillis()
        button.touch(start, MotionEvent.ACTION_DOWN)
        shadowOf(Looper.getMainLooper()).idleFor(ViewConfiguration.getLongPressTimeout() + 300L, TimeUnit.MILLISECONDS)
        assertTrue(button.isPressed)
        assertEquals("Triangle pad, 0 taps", button.contentDescription)
        button.touch(start, MotionEvent.ACTION_UP)
        assertEquals("Triangle pad, 1 tap", button.contentDescription)
    }

    @Test
    fun cancellationAndDraggingOutsideDoNotActivate() = withButton { button ->
        val start = SystemClock.uptimeMillis()
        button.touch(start, MotionEvent.ACTION_DOWN)
        button.touch(start, MotionEvent.ACTION_CANCEL)
        assertFalse(button.isPressed)
        button.touch(start, MotionEvent.ACTION_DOWN)
        button.touch(start, MotionEvent.ACTION_MOVE, -200f)
        button.touch(start, MotionEvent.ACTION_UP, -200f)
        assertEquals("Triangle pad, 0 taps", button.contentDescription)
        assertFalse(button.isActivated)
    }

    @Test
    fun keyboardAndAccessibilityShareTheClickPath() = withButton { button ->
        assertEquals(Button::class.java.name, button.accessibilityClassName)
        button.dispatchKeyEvent(KeyEvent(KeyEvent.ACTION_DOWN, KeyEvent.KEYCODE_ENTER))
        button.dispatchKeyEvent(KeyEvent(KeyEvent.ACTION_UP, KeyEvent.KEYCODE_ENTER))
        assertEquals("Triangle pad, 1 tap", button.contentDescription)
        assertTrue(button.performAccessibilityAction(AccessibilityNodeInfo.ACTION_CLICK, null))
        assertEquals("Triangle pad, 2 taps", button.contentDescription)
        button.isEnabled = false
        assertFalse(button.performClick())
        assertEquals("Triangle pad, 2 taps", button.contentDescription)
    }

    @Test
    fun eachPadDispatchesOnlyItsOwnLocalAction() = withButton { button ->
        val actions = mutableListOf<String>()
        Pad.entries.forEach { pad ->
            button.bind(pad) { actions.add(it.actionId) }
            button.performClick()
        }
        assertEquals(listOf("local.triangle", "local.circle", "local.square", "local.cross"), actions)
    }
}
