package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.view.MotionEvent
import android.widget.Button
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class SecurityTouchTest {
    // Every developer dialog goes through DevMenu.show, also the confirmations that act on the PC.
    @Test fun developerDialogsIgnoreTapsThroughAnotherWindow() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val menu = DevMenu(activity.findViewById<Button>(R.id.dev_menu), emptyList())
            var confirmed = 0
            val dialog = menu.show(AlertDialog.Builder(menu.context).setMessage("Stop?")
                .setPositiveButton(android.R.string.ok) { _, _ -> confirmed++ })
            shadowOf(Looper.getMainLooper()).idle()
            val window = dialog.window!!.decorView

            assertTrue(window.filterTouchesWhenObscured)
            val covered = touch(MotionEvent.FLAG_WINDOW_IS_OBSCURED)
            assertFalse(window.dispatchTouchEvent(covered))
            covered.recycle()
            shadowOf(Looper.getMainLooper()).idle()
            assertEquals(0, confirmed)
        }
    }

    private fun touch(flags: Int): MotionEvent {
        val pointer = MotionEvent.PointerProperties().apply { id = 0 }
        val position = MotionEvent.PointerCoords().apply { x = 1f; y = 1f }
        return MotionEvent.obtain(0, 0, MotionEvent.ACTION_DOWN, 1, arrayOf(pointer), arrayOf(position),
            0, 0, 1f, 1f, 0, 0, 0, flags)
    }
}
