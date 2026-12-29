package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.content.SharedPreferences
import java.net.InetAddress

/**
 * What the app remembers to connect by itself. It is private to the app and, like all of its data, outside
 * backups. A value that the app would not have written reads as nothing saved.
 */
internal class ConnectionChoice(context: Context) {
    private val preferences = context.getSharedPreferences(NAME, Context.MODE_PRIVATE)

    /** Null until the first Connect. False after Disconnect. */
    var automatic: Boolean?
        get() = preferences.all[AUTOMATIC] as? Boolean
        set(value) = edit {
            if (value == null) remove(AUTOMATIC) else putBoolean(AUTOMATIC, value)
        }

    /** The last Wi-Fi address of the PC. Null for USB only. */
    var wifi: InetAddress?
        get() = (preferences.all[WIFI] as? String)?.let(WifiTarget::parse)
        set(value) = edit { putString(WIFI, value?.hostAddress) }

    var project: String?
        get() = (preferences.all[PROJECT] as? String)?.takeIf(::validProjectName)
        set(value) = edit { putString(PROJECT, value) }

    private fun edit(change: SharedPreferences.Editor.() -> Unit) {
        preferences.edit().apply(change).apply()
    }

    internal companion object {
        const val NAME = "connection"
        const val AUTOMATIC = "automatic"
        const val WIFI = "wifi"
        const val PROJECT = "project"
    }
}
