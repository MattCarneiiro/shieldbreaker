package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.os.Looper
import android.view.View
import android.widget.TextView
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class DeckThemeTest {
    private val context get() = RuntimeEnvironment.getApplication()

    private val old get() = context.getSharedPreferences("deck_layout", Context.MODE_PRIVATE)

    /** What the version with pages kept: they are nested deeper than the messages of the PC. */
    private val pages = """{"version":1,"selectedPage":1,"theme":"high_contrast","pages":[{"name":"Home"},""" +
        """{"name":"Work","buttons":[{"name":"Run","action":"demo.increment"}],"widgets":["clock"]}]}"""

    @Test fun theThemeSurvivesTheUpdateAndTheOldPagesAreLeftAlone() {
        old.edit().putString("layout", pages).commit()
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            assertEquals(DeckTheme.HIGH_CONTRAST, DeckTheme.current)
            assertEquals(controller.get().getColor(R.color.contrast_ink_soft),
                controller.get().findViewById<TextView>(R.id.connection).currentTextColor)
        }
        assertEquals(mapOf("layout" to pages), old.all)
    }

    @Test fun aNewChoiceWinsOverTheOldOne() {
        old.edit().putString("layout", pages).commit()
        Robolectric.buildActivity(MainActivity::class.java).setup().use { select(it.get(), 0) }
        Robolectric.buildActivity(MainActivity::class.java).setup().use {
            assertEquals(DeckTheme.ORIGINAL, DeckTheme.current)
        }
        assertEquals(mapOf("layout" to pages), old.all)
    }

    @Test fun anythingElseInTheOldPagesKeepsTheOriginalTheme() {
        for (content in listOf("", "{", "[]", """{"theme":7}""", """{"theme":"neon"}""")) {
            old.edit().putString("layout", content).commit()
            assertEquals(content, DeckTheme.ORIGINAL, DeckTheme.saved(context))
        }
        old.edit().putInt("layout", 3).commit()
        assertEquals(DeckTheme.ORIGINAL, DeckTheme.saved(context))
    }

    @Test fun selectorRecolorsTheScreenAndStaysForTheNextTime() {
        saveScreen("tool:changes", "live:clock")
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val connection = activity.findViewById<TextView>(R.id.connection)
            assertEquals(activity.getColor(R.color.ink_soft), connection.currentTextColor)
            select(activity, 1)
            assertEquals(DeckTheme.HIGH_CONTRAST, DeckTheme.current)
            assertEquals(activity.getColor(R.color.contrast_ink_soft), connection.currentTextColor)
            assertEquals("Review code", activity.tile("tool:changes").text.toString())
        }
        Robolectric.buildActivity(MainActivity::class.java).setup().use {
            assertEquals(DeckTheme.HIGH_CONTRAST, DeckTheme.current)
        }
    }

    @Test fun changingPaletteKeepsPendingActionAndConnectionStatus() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val panel = RemotePanel(activity)
            val indicator = ConnectionIndicator(TextView(activity), TextView(activity))
            val queue = RemoteActions()
            panel.attach(queue)
            val tile = activity.findViewById<View>(R.id.increment_pc)
            tile.performClick()
            indicator.session(ReconnectSession.State.CONNECTED, R.string.usb)
            indicator.snapshot(HostSnapshot(Transport.USB, 25))
            DeckTheme.current = DeckTheme.HIGH_CONTRAST
            panel.applyTheme()
            indicator.applyTheme()
            assertEquals(25L, indicator.status.uptimeSeconds)
            assertEquals(RemoteAction.INCREMENT, panel.unresolvedAction)
            assertFalse(tile.isEnabled)
            panel.complete(requireNotNull(queue.processNext(0) {
                ProbeReply(feedback = ActionFeedback(ActionStatus.EXECUTED, 1))
            }))
            assertTrue(tile.isEnabled)
            val feedback = activity.findViewById<TextView>(R.id.action_result)
            assertTrue(feedback.text.startsWith("PC counter · 1"))
            assertNull(queue.processNext(0) { error("Theme change sent a second action") })
        }
    }

    private fun select(activity: MainActivity, index: Int) {
        activity.findViewById<View>(R.id.choose_theme).performClick()
        shadowOf(ShadowAlertDialog.getLatestAlertDialog()).clickOnItem(index)
        shadowOf(Looper.getMainLooper()).idle()
    }
}
