package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Bundle
import android.os.Looper
import android.view.View
import android.widget.EditText
import android.widget.TextView
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Robolectric
import org.robolectric.Shadows.shadowOf
import org.robolectric.shadows.ShadowAlertDialog
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24])
class DeckPagesTest {
    @Test fun createThroughPickerRestoreActivityAndDelete() {
        val saved = Bundle()
        fun dialog() = ShadowAlertDialog.getLatestAlertDialog()
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            activity.findViewById<View>(R.id.pages).performClick()
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            shadowOf(Looper.getMainLooper()).idle()
            val editor = dialog()
            editor.findViewById<EditText>(R.id.page_input).setText("Media")
            editor.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            assertTrue(activity.findViewById<View>(R.id.empty_page).isShown)
            assertEquals(0, activity.tiles.childCount)
            controller.saveInstanceState(saved)
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(saved).use { controller ->
            val activity = controller.get()
            assertEquals("Media", activity.findViewById<TextView>(R.id.deck_title).text)
            activity.findViewById<View>(R.id.pages).performClick()
            dialog().getButton(AlertDialog.BUTTON_NEGATIVE).performClick()
            shadowOf(Looper.getMainLooper()).idle()
            dialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            shadowOf(Looper.getMainLooper()).idle()
            assertEquals("Home", activity.findViewById<TextView>(R.id.deck_title).text)
            assertEquals("Home is never empty", 4, activity.tiles.childCount)
        }
    }

    @Test fun protectedHomeAndUniqueNames() {
        val pages = DeckPages(null, "Home")
        assertFalse(pages.rename("New home"))
        pages.deleteSelected()
        assertEquals(listOf(pages.home), pages.pages)
        assertFalse(pages.create(" HOME "))
        assertFalse(pages.create("  "))
        assertTrue(pages.create(" Music "))
        val id = pages.selected.id
        assertFalse(pages.rename("home"))
        assertTrue(pages.rename("Media"))
        assertEquals(DeckPage(id, "Media"), pages.selected)
    }

    @Test fun aChangeOfLanguageKeepsAPageWithTheNewNameOfHome() {
        val pages = DeckPages(null, "Home")
        assertTrue(pages.create("Início"))
        val restored = DeckPages(pages.save(), "Início")
        assertEquals(listOf("Início", "Início"), restored.pages.map { it.name })
        assertEquals(pages.selected, restored.selected)
        // The page keeps its name in the editor, and the rules for new names stay.
        assertTrue(restored.rename("Início"))
        assertFalse(restored.create("início"))
    }

    @Test fun restoreSelectionAndDeleteOnlyTheSelectedPage() {
        val pages = DeckPages(null, "Home")
        pages.create("Work")
        val work = pages.selected
        pages.create("Play")
        pages.select(work)
        val restored = DeckPages(pages.save(), "Home")
        assertEquals(work, restored.selected)
        restored.deleteSelected()
        assertEquals(restored.home, restored.selected)
        assertEquals(listOf("Home", "Play"), restored.pages.map { it.name })
    }
}
