package io.github.mattcarneiiro.shieldbreaker

import android.os.Bundle
import android.os.Looper
import android.view.View
import android.view.WindowInsetsController
import android.view.WindowManager
import android.widget.TextView
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class FullscreenTest {
    @Test
    fun togglePreservesPadsAndChoiceAcrossFocusAndRecreation() {
        val saved = Bundle()
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val toggle = activity.findViewById<ShardButton>(R.id.fullscreen)
            activity.onWindowFocusChanged(true)
            assertEquals("Exit fullscreen", toggle.contentDescription)
            assertEquals(0, activity.window.attributes.flags and WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            activity.findViewById<View>(R.id.open_touch).performClick()
            activity.findViewById<View>(R.id.circle).performClick()
            toggle.performClick()
            activity.findViewById<View>(R.id.wifi).performClick()
            ShadowAlertDialog.getLatestAlertDialog().cancel()
            activity.onWindowFocusChanged(false)
            activity.onWindowFocusChanged(true)
            assertEquals("Enter fullscreen", toggle.contentDescription)
            assertEquals("Pads tested · 1/4", activity.findViewById<TextView>(R.id.progress_label).text)
            controller.saveInstanceState(saved)
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(saved).use { controller ->
            val activity = controller.get()
            val toggle = activity.findViewById<ShardButton>(R.id.fullscreen)
            assertEquals("Enter fullscreen", toggle.contentDescription)
            toggle.performClick()
            assertEquals("Exit fullscreen", toggle.contentDescription)
            assertEquals("Disconnected", activity.findViewById<TextView>(R.id.connection).text)
            assertEquals("Pads tested · 1/4", activity.findViewById<TextView>(R.id.progress_label).text)
        }
    }

    @Test
    fun thePlacesGiveTheirRoomToTheKeyboard() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val dock = activity.findViewById<View>(R.id.dock)
            val plate = activity.findViewById<PlateLayout>(R.id.plate)
            fun keyboard(height: Int) {
                plate.keyboard = { height }
                plate.requestLayout()
                shadowOf(Looper.getMainLooper()).idle()
            }
            keyboard(800)
            assertEquals(View.GONE, dock.visibility)
            keyboard(0)
            assertEquals(View.VISIBLE, dock.visibility)
        }
    }

    @Test
    @Config(sdk = [24])
    @Suppress("DEPRECATION")
    fun legacyModeRestoresImmersiveFlagsOnlyWhenEnabled() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val decor = activity.window.decorView
            val toggle = activity.findViewById<ShardButton>(R.id.fullscreen)
            val mask = View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY or View.SYSTEM_UI_FLAG_FULLSCREEN or
                View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
            assertEquals(mask, decor.systemUiVisibility and mask)
            decor.systemUiVisibility = View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
            activity.onWindowFocusChanged(true)
            assertEquals(mask or View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR, decor.systemUiVisibility)
            toggle.performClick()
            activity.onWindowFocusChanged(true)
            assertEquals(View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR, decor.systemUiVisibility)
        }
    }

    @Test
    @Config(sdk = [35])
    fun modernWindowAllowsTransientSystemBars() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            activity.onWindowFocusChanged(true)
            val bars = requireNotNull(activity.window.decorView.windowInsetsController)
            assertEquals(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE, bars.systemBarsBehavior)
        }
    }
}
