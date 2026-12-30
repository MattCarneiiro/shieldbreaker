package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.graphics.Bitmap
import android.graphics.Canvas
import android.util.AttributeSet
import android.view.View
import android.view.View.MeasureSpec
import org.junit.After
import org.junit.Assert.*
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

/** The plate and the seams are kept as pictures. An old picture must never stay after something changed. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class StillPictureTest {
    private val activity = Robolectric.buildActivity(Activity::class.java).setup().get()
    private val none: AttributeSet = Robolectric.buildAttributeSet().build()

    @Before @After fun original() {
        DeckTheme.current = DeckTheme.ORIGINAL
    }

    private fun size(view: View, width: Int, height: Int) {
        view.measure(MeasureSpec.makeMeasureSpec(width, MeasureSpec.EXACTLY), MeasureSpec.makeMeasureSpec(height, MeasureSpec.EXACTLY))
        view.layout(0, 0, width, height)
    }

    private fun picture(view: View) =
        Bitmap.createBitmap(view.width, view.height, Bitmap.Config.ARGB_8888).also { view.draw(Canvas(it)) }

    @Test fun plateFollowsThemeAndSizeAndFillsTheWholeWindow() {
        val plate = PlateLayout(activity, none)
        size(plate, 301, 501)
        val first = picture(plate)
        assertTrue(first.sameAs(picture(plate)))
        for ((x, y) in listOf(0 to 0, 300 to 0, 0 to 500, 300 to 500)) assertEquals(255, first.getPixel(x, y) ushr 24)

        DeckTheme.current = DeckTheme.HIGH_CONTRAST
        plate.applyTheme()
        val contrast = picture(plate)
        assertEquals(activity.role(R.color.canvas), contrast.getPixel(150, 250))
        assertFalse(first.sameAs(contrast))

        DeckTheme.current = DeckTheme.ORIGINAL
        plate.applyTheme()
        assertTrue(first.sameAs(picture(plate)))

        size(plate, 501, 301)
        assertEquals(255, picture(plate).getPixel(500, 300) ushr 24)
    }

    @Test fun seamsFollowThePowerTheThemeAndTheSize() {
        val pad = ControllerView(activity, none)
        size(pad, 564, 344)
        val dark = picture(pad)
        assertTrue(dark.sameAs(picture(pad)))

        pad.power = 1f
        val lit = picture(pad)
        assertFalse(dark.sameAs(lit))
        assertTrue(lit.sameAs(picture(pad)))

        DeckTheme.current = DeckTheme.HIGH_CONTRAST
        pad.applyTheme()
        assertFalse(lit.sameAs(picture(pad)))
        DeckTheme.current = DeckTheme.ORIGINAL
        pad.applyTheme()
        assertTrue(lit.sameAs(picture(pad)))

        pad.power = .5f
        assertFalse(lit.sameAs(picture(pad)))
        pad.power = 0f
        assertTrue(dark.sameAs(picture(pad)))

        size(pad, 400, 300)
        assertEquals(400, picture(pad).width)
    }
}
