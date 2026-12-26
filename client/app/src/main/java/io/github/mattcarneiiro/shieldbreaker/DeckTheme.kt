package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.content.res.ColorStateList
import android.widget.Button

internal enum class DeckTheme(val id: String, val label: Int) {
    ORIGINAL("original", R.string.theme_original),
    HIGH_CONTRAST("high_contrast", R.string.theme_high_contrast);

    fun color(context: Context, role: Int): Int {
        val resource = if (this == HIGH_CONTRAST) when (role) {
            R.color.canvas -> R.color.contrast_canvas
            R.color.primary -> R.color.contrast_primary
            R.color.secondary -> R.color.contrast_secondary
            R.color.lime -> R.color.contrast_accent
            R.color.amber -> R.color.contrast_warning
            R.color.divider -> R.color.contrast_divider
            R.color.deck_surface -> R.color.contrast_surface
            else -> role
        } else role
        return context.getColor(resource)
    }

    fun button(button: Button) {
        val context = button.context
        val states = arrayOf(intArrayOf(-android.R.attr.state_enabled),
            intArrayOf(android.R.attr.state_focused), intArrayOf())
        val fill = if (this == ORIGINAL) R.color.divider else R.color.lime
        val text = if (this == ORIGINAL) R.color.primary else R.color.canvas
        // Give the platform drawable an explicit tint on API 24. Clearing its tint can leave a white fill.
        button.backgroundTintList = ColorStateList(states, intArrayOf(
            color(context, R.color.deck_surface), color(context, R.color.primary), color(context, fill)
        ))
        button.setTextColor(ColorStateList(states, intArrayOf(
            color(context, R.color.secondary), color(context, R.color.canvas), color(context, text)
        )))
    }

    companion object {
        fun restore(id: String?) = entries.find { it.id == id } ?: ORIGINAL
    }
}
