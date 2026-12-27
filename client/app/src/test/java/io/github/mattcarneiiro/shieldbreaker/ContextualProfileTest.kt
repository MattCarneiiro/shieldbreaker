package io.github.mattcarneiiro.shieldbreaker

import android.os.Bundle
import android.os.Looper
import android.view.View
import android.widget.LinearLayout
import android.widget.TextView
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class ContextualProfileTest {
    @Test fun profileDisplaysTemporaryContentAndRestoresTheManualPage() {
        val setup = DeckPages(null, "Home").apply {
            create("Escrita")
            saveButton(null, "Count", RemoteAction.INCREMENT)
            addWidget(DeckWidget.CLOCK)
            create("Manual")
        }
        val initial = Bundle().apply { putBundle("pages", setup.save()) }
        Robolectric.buildActivity(MainActivity::class.java).setup(initial).use { controller ->
            val activity = controller.get()
            val title = activity.findViewById<TextView>(R.id.deck_title)
            val custom = activity.findViewById<LinearLayout>(R.id.custom_controls)
            val widgets = activity.findViewById<LinearLayout>(R.id.widget_controls)
            fun persistedSelection(): String {
                val saved = requireNotNull(DeckLayoutStore(activity).load())
                return DeckPages(saved.pages, "Home").selected.name
            }
            fun pages() {
                activity.findViewById<View>(R.id.pages).performClick()
                shadowOf(Looper.getMainLooper()).idle()
            }
            activity.updateContextProfile("Escrita")
            assertEquals("Manual", title.text)
            pages()
            ShadowAlertDialog.getLatestAlertDialog().findViewById<View>(R.id.automatic_profiles).performClick()
            activity.updateContextProfile("ESCRITA")
            assertEquals("Escrita", title.text)
            val button = (custom.getChildAt(0) as LinearLayout).getChildAt(0) as TextView
            assertEquals("Count", button.text)
            assertFalse(button.isEnabled)
            assertNull(custom.findViewWithTag<View>("edit_0"))
            assertTrue(widgets.isShown)
            assertNull(widgets.findViewWithTag<View>(WidgetPanel.removeTag(DeckWidget.CLOCK)))
            activity.updateContextProfile("Escrita")
            assertSame(button, (custom.getChildAt(0) as LinearLayout).getChildAt(0))
            assertEquals("Manual", persistedSelection())

            activity.updateContextProfile("Unknown")
            assertEquals("Manual", title.text)
            activity.updateContextProfile("Escrita")
            activity.updateContextProfile(null)
            assertEquals("Manual", title.text)
            activity.updateContextProfile("Escrita")
            pages()
            shadowOf(ShadowAlertDialog.getLatestAlertDialog()).clickOnItem(0)
            shadowOf(Looper.getMainLooper()).idle()
            activity.updateContextProfile("Escrita")
            assertEquals("Home", title.text)
            assertEquals("Home", persistedSelection())
        }
    }
}
