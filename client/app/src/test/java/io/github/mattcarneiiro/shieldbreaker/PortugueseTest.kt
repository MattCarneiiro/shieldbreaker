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

    @Test @Config(qualifiers = "pt-rBR") fun aTabletInPortugueseReadsPortuguese() {
        assertEquals("Sua tela está vazia", context.getString(R.string.screen_empty))
        assertEquals("2 toques", context.resources.getQuantityString(R.plurals.pad_taps, 2, 2))
        assertEquals("1 toque", context.resources.getQuantityString(R.plurals.pad_taps, 1, 1))
    }

    @Test @Config(qualifiers = "pt-rPT") fun portugalReadsTheSameTexts() =
        assertEquals("Sua tela está vazia", context.getString(R.string.screen_empty))

    @Test @Config(qualifiers = "fr-rFR") fun anyOtherLanguageReadsEnglish() =
        assertEquals("Your screen is empty", context.getString(R.string.screen_empty))

    @Test fun aScreenKeepsTheNamesOfTheOwnerAndTranslatesTheOthers() {
        saveScreen(ScreenLayout("0123456789abcdef", listOf(ScreenPage("Início",
            listOf(ScreenPiece("action:app.notepad", "Rascunho"), ScreenPiece("tool:changes"))))))
        for ((language, review) in listOf("en-rUS" to "Review code", "pt-rBR" to "Revisar código")) {
            RuntimeEnvironment.setQualifiers(language)
            Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
                val activity = controller.get()
                assertEquals("Rascunho", activity.tile("action:app.notepad").text.toString())
                assertEquals(review, activity.tile("tool:changes").text.toString())
            }
        }
    }
}
