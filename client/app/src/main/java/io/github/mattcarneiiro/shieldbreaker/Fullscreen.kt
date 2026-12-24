package io.github.mattcarneiiro.shieldbreaker

import android.os.Build
import android.view.View
import android.view.Window
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.widget.ImageButton

/** The choice belongs to this Activity. A temporary edge swipe never changes it. */
internal class Fullscreen(
    private val window: Window,
    private val button: ImageButton,
    initial: Boolean
) {
    var enabled = initial
        private set

    init {
        button.setOnClickListener {
            enabled = !enabled
            applyMode()
        }
        applyMode()
    }

    fun applyMode() {
        val action = if (enabled) R.string.exit_fullscreen else R.string.enter_fullscreen
        button.contentDescription = button.context.getString(action)
        button.setImageResource(if (enabled) R.drawable.exit_fullscreen else R.drawable.enter_fullscreen)
        if (Build.VERSION.SDK_INT >= 26) button.tooltipText = button.contentDescription
        if (Build.VERSION.SDK_INT >= 30) {
            // The controller may first become available when the window receives focus.
            val controller = window.decorView.windowInsetsController ?: return
            val bars = WindowInsets.Type.systemBars()
            if (enabled) {
                controller.systemBarsBehavior = WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
                controller.hide(bars)
            } else {
                controller.show(bars)
            }
        } else {
            applyLegacyMode()
        }
    }

    @Suppress("DEPRECATION")
    private fun applyLegacyMode() {
        val decor = window.decorView
        val mask = View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY or
            View.SYSTEM_UI_FLAG_FULLSCREEN or View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
        val current = decor.systemUiVisibility
        decor.systemUiVisibility = if (enabled) current or mask else current and mask.inv()
    }
}
