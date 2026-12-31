package io.github.mattcarneiiro.shieldbreaker

import android.widget.TextView
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

/** The app follows the language of Android. What is saved or sent stays the same. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class PortugueseTest {
    private val context get() = RuntimeEnvironment.getApplication()

    private fun title(activity: MainActivity) = activity.findViewById<TextView>(R.id.deck_title).text.toString()

    @Test @Config(qualifiers = "pt-rBR") fun aTabletInPortugueseReadsPortuguese() {
        assertEquals("Início", context.getString(R.string.page_home))
        assertEquals("2 toques", context.resources.getQuantityString(R.plurals.pad_taps, 2, 2))
        assertEquals("1 toque", context.resources.getQuantityString(R.plurals.pad_taps, 1, 1))
    }

    @Test @Config(qualifiers = "pt-rPT") fun portugalReadsTheSameTexts() =
        assertEquals("Início", context.getString(R.string.page_home))

    @Test @Config(qualifiers = "fr-rFR") fun anyOtherLanguageReadsEnglish() =
        assertEquals("Home", context.getString(R.string.page_home))

    @Test @Config(qualifiers = "pt-rBR") fun everyActionNameFitsTheNameOfAButton() {
        for (action in RemoteAction.entries) {
            val name = context.getString(ActionLook.of(action).label)
            assertTrue(name, name.length <= DeckPages.MAX_BUTTON_NAME)
        }
    }

    @Test fun savedPagesStayWhenTheLanguageChanges() {
        val store = DeckLayoutStore(context)
        store.save(DeckPages(null, "Home").apply {
            create("Início")
            assertTrue(saveButton(null, "Notepad", RemoteAction.OPEN_NOTEPAD))
        }, DeckTheme.ORIGINAL)
        val saved = requireNotNull(store.load()).pages

        for ((language, home) in listOf("en-rUS" to "Home", "pt-rBR" to "Início", "en-rUS" to "Home")) {
            RuntimeEnvironment.setQualifiers(language)
            Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
                val activity = controller.get()
                // The selected page is the one of the user, with its own name in both languages.
                assertEquals("Início", title(activity))
                assertEquals(1, activity.tiles.childCount)
                activity.tap(R.id.place_control)
                activity.tap(R.id.place_home)
                val tabs = activity.findViewById<android.view.ViewGroup>(R.id.tabs)
                assertEquals(listOf(home, "Início"), (0 until tabs.childCount).map { (tabs.getChildAt(it) as TextView).text.toString() })
                assertEquals(saved.getStringArrayList("names"), requireNotNull(store.load()).pages.getStringArrayList("names"))
            }
        }
    }
}
