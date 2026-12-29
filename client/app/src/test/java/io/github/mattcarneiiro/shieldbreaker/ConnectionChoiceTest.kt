package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class ConnectionChoiceTest {
    private val context: Context get() = RuntimeEnvironment.getApplication()
    private val preferences get() = context.getSharedPreferences(ConnectionChoice.NAME, Context.MODE_PRIVATE)

    @Test
    fun startsEmptyAndKeepsWhatWasSaved() {
        val choice = ConnectionChoice(context)
        assertNull(choice.automatic)
        assertNull(choice.wifi)
        assertNull(choice.project)
        choice.automatic = false
        choice.wifi = WifiTarget.parse("192.168.1.10")
        choice.project = "Notes"
        val restored = ConnectionChoice(context)
        assertEquals(false, restored.automatic)
        assertEquals("192.168.1.10", restored.wifi?.hostAddress)
        assertEquals("Notes", restored.project)
        restored.automatic = null
        restored.wifi = null
        restored.project = null
        assertEquals(emptyMap<String, Any>(), preferences.all)
    }

    @Test
    fun invalidDataReadsAsNothingSaved() {
        for (address in listOf("127.0.0.1", "8.8.8.8", "pc.local", "")) {
            preferences.edit().clear().putString(ConnectionChoice.WIFI, address).commit()
            assertNull(address, ConnectionChoice(context).wifi)
        }
        preferences.edit().clear()
            .putString(ConnectionChoice.AUTOMATIC, "true")
            .putInt(ConnectionChoice.WIFI, 1)
            .putString(ConnectionChoice.PROJECT, "../secret")
            .commit()
        val choice = ConnectionChoice(context)
        assertNull(choice.automatic)
        assertNull(choice.wifi)
        assertNull(choice.project)
    }
}
