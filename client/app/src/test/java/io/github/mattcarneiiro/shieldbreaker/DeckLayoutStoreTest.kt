package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.content.Context
import android.os.Bundle
import android.os.Looper
import android.view.View
import android.widget.EditText
import android.widget.LinearLayout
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
class DeckLayoutStoreTest {
    @Test fun restoresAllItemsOnFreshLaunchWithNoActivityState() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            activity.findViewById<View>(R.id.pages).performClick()
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            idle()
            dialog().findViewById<EditText>(R.id.page_input).setText("Work")
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            val panel = activity.findViewById<LinearLayout>(R.id.custom_controls)
            panel.findViewWithTag<View>("add_button").performClick()
            dialog().findViewById<EditText>(R.id.button_input).setText("Count")
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            panel.findViewWithTag<View>("add_widget").performClick()
            shadowOf(dialog()).clickOnItem(1)
            idle()
            activity.findViewById<View>(R.id.choose_theme).performClick()
            shadowOf(dialog()).clickOnItem(1)
            idle()
        }
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val panel = activity.findViewById<LinearLayout>(R.id.custom_controls)
            val button = (panel.getChildAt(0) as LinearLayout).getChildAt(0) as TextView
            assertEquals("Work", activity.findViewById<TextView>(R.id.deck_title).text)
            assertEquals("Count", button.text)
            assertFalse(button.isEnabled)
            assertEquals("Disconnected", activity.findViewById<TextView>(R.id.connection).text)
            assertFalse(activity.findViewById<View>(R.id.action_result).isShown)
            assertNotNull(activity.findViewById<LinearLayout>(R.id.widget_controls)
                .findViewWithTag<View>(WidgetPanel.removeTag(DeckWidget.CONNECTION)))
            assertEquals(activity.getColor(R.color.contrast_accent),
                activity.findViewById<TextView>(R.id.choose_theme).currentTextColor)
        }
    }

    @Test fun preservesOrderRenamesAndRemovalsAcrossSaves() {
        val context = RuntimeEnvironment.getApplication()
        val pages = DeckPages(null, "Home")
        pages.create("Work")
        val work = pages.selected
        pages.saveButton(null, "Count", RemoteAction.INCREMENT)
        pages.saveButton(null, "Reset", RemoteAction.RESET)
        pages.addWidget(DeckWidget.UPTIME)
        pages.addWidget(DeckWidget.CLOCK)
        pages.create("Play")
        pages.select(work)
        pages.rename("Desk")
        pages.removeButton(0)
        pages.removeWidget(DeckWidget.UPTIME)
        val store = DeckLayoutStore(context)
        store.save(pages, DeckTheme.HIGH_CONTRAST)
        val restored = DeckPages(requireNotNull(DeckLayoutStore(context).load()).pages, "Home")
        assertEquals(listOf("Home", "Desk", "Play"), restored.pages.map { it.name })
        assertEquals(work.id, restored.selected.id)
        assertEquals(listOf(DeckButton("Reset", RemoteAction.RESET)), restored.buttons)
        assertEquals(listOf(DeckWidget.CLOCK), restored.widgets)
        restored.deleteSelected()
        store.save(restored, DeckTheme.ORIGINAL)
        val final = requireNotNull(store.load())
        val finalPages = DeckPages(final.pages, "Home")
        assertEquals(listOf("Home", "Play"), finalPages.pages.map { it.name })
        assertEquals(finalPages.home, finalPages.selected)
        assertEquals(DeckTheme.ORIGINAL, final.theme)
    }

    @Test fun malformedStorageFallsBackAndUnknownItemsAreSkipped() {
        val context = RuntimeEnvironment.getApplication()
        val preferences = context.getSharedPreferences("deck_layout", Context.MODE_PRIVATE)
        val store = DeckLayoutStore(context)
        preferences.edit().putString("layout", "{").apply()
        assertNull(store.load())
        preferences.edit().putString("layout", """
            {"version":1,"selectedPage":"missing","theme":"future","pages":[
              {"id":"work","name":"Work","widgets":["clock","missing","clock"],
               "buttons":[{"label":"Bad","action":"missing"},{"label":"Count","action":"counter.increment"}]},
              {"id":"work","name":"Duplicate"},{"name":"Missing ID"}]}
        """.trimIndent()).apply()
        val layout = requireNotNull(store.load())
        val pages = DeckPages(layout.pages, "Home")
        assertEquals(DeckTheme.ORIGINAL, layout.theme)
        assertEquals(pages.home, pages.selected)
        assertEquals(listOf("Home", "Work"), pages.pages.map { it.name })
        pages.select(pages.pages.last())
        assertEquals(listOf(DeckWidget.CLOCK), pages.widgets)
        assertEquals(listOf(DeckButton("Count", RemoteAction.INCREMENT)), pages.buttons)
    }

    @Test fun importsLegacyActivityStateWithoutOverwritingStoredLayout() {
        val legacy = DeckPages(null, "Home").apply { create("Legacy") }
        val state = Bundle().apply {
            putBundle("pages", legacy.save())
            putString("deck_theme", DeckTheme.HIGH_CONTRAST.id)
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(state).use { controller ->
            assertEquals("Legacy", controller.get().findViewById<TextView>(R.id.deck_title).text)
        }
        val current = DeckPages(null, "Home").apply { create("Current") }
        val store = DeckLayoutStore(RuntimeEnvironment.getApplication())
        assertEquals(DeckTheme.HIGH_CONTRAST, store.load()?.theme)
        store.save(current, DeckTheme.ORIGINAL)
        Robolectric.buildActivity(MainActivity::class.java).setup(state).use { controller ->
            val activity = controller.get()
            assertEquals("Current", activity.findViewById<TextView>(R.id.deck_title).text)
            assertEquals(activity.getColor(R.color.lime),
                activity.findViewById<TextView>(R.id.choose_theme).currentTextColor)
        }
    }

    private fun dialog() = ShadowAlertDialog.getLatestAlertDialog()
    private fun idle() = shadowOf(Looper.getMainLooper()).idle()
}
