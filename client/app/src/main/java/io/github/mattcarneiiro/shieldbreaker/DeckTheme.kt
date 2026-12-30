package io.github.mattcarneiiro.shieldbreaker

import android.content.Context

/** The ids are stored and exported, so they never change. */
internal enum class DeckTheme(val id: String, val label: Int) {
    ORIGINAL("original", R.string.theme_original),
    HIGH_CONTRAST("high_contrast", R.string.theme_high_contrast);

    /** The color of a role. Every role of design/tokens.json has one value for each theme. */
    fun color(context: Context, role: Int): Int = context.getColor(if (this == ORIGINAL) role else when (role) {
        R.color.canvas -> R.color.contrast_canvas
        R.color.shell_low -> R.color.contrast_shell_low
        R.color.shell -> R.color.contrast_shell
        R.color.shell_high -> R.color.contrast_shell_high
        R.color.edge -> R.color.contrast_edge
        R.color.ink -> R.color.contrast_ink
        R.color.ink_soft -> R.color.contrast_ink_soft
        R.color.ink_faint -> R.color.contrast_ink_faint
        R.color.light -> R.color.contrast_light
        R.color.core -> R.color.contrast_core
        R.color.depth -> R.color.contrast_depth
        R.color.heat -> R.color.contrast_heat
        R.color.danger -> R.color.contrast_danger
        else -> role
    })

    companion object {
        /** The theme on the screen. Screens and dialogs read it on the main thread. */
        var current = ORIGINAL

        fun restore(id: String?) = entries.find { it.id == id } ?: ORIGINAL
    }
}

/** The color of a role in the theme on the screen. */
internal fun Context.role(role: Int) = DeckTheme.current.color(this, role)
