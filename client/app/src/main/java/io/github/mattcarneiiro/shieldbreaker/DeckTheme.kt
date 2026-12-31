package io.github.mattcarneiiro.shieldbreaker

import android.content.Context

/** The ids are stored, so they never change. */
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

        /**
         * The chosen theme. Older versions kept it with the pages of the tablet, which are read only for this and
         * otherwise left alone.
         */
        fun saved(context: Context): DeckTheme {
            val own = context.getSharedPreferences(LOOK, Context.MODE_PRIVATE).all[KEY] as? String
            if (own != null) return restore(own)
            val old = context.getSharedPreferences("deck_layout", Context.MODE_PRIVATE).all["layout"] as? String
            return restore(old?.let(::themeIn))
        }

        private fun themeIn(layout: String): String? = try {
            org.json.JSONObject(layout).opt("theme") as? String
        } catch (_: org.json.JSONException) {
            null
        }

        fun save(context: Context, theme: DeckTheme) =
            context.getSharedPreferences(LOOK, Context.MODE_PRIVATE).edit().putString(KEY, theme.id).apply()

        private const val LOOK = "look"
        private const val KEY = "theme"
    }
}

/** The color of a role in the theme on the screen. */
internal fun Context.role(role: Int) = DeckTheme.current.color(this, role)
