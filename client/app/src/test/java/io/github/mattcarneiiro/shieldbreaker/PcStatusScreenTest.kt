package io.github.mattcarneiiro.shieldbreaker

import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Bundle
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.ScrollView
import java.io.File
import java.time.Duration
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@Config(qualifiers = "w600dp-h960dp-port-xhdpi")
class PcStatusTabletPortraitTest : PcStatusGallery() {
    @Test fun portrait() = render(1200, 1920, "portrait", DeckTheme.ORIGINAL)
    @Test fun portraitContrast() = render(1200, 1920, "portrait-contrast", DeckTheme.HIGH_CONTRAST)
}

@Config(qualifiers = "w960dp-h600dp-land-xhdpi")
class PcStatusTabletLandscapeTest : PcStatusGallery() {
    @Test fun landscape() = render(1920, 1200, "landscape", DeckTheme.ORIGINAL)
    @Test fun landscapeContrast() = render(1920, 1200, "landscape-contrast", DeckTheme.HIGH_CONTRAST)
}

@Config(qualifiers = "pt-rBR-w960dp-h600dp-land-xhdpi")
class PcStatusPortugueseTest : PcStatusGallery() {
    @Test fun portuguese() = render(1920, 1200, "landscape-pt", DeckTheme.ORIGINAL)
}

@Config(qualifiers = "pt-rBR-w360dp-h640dp-port-xhdpi")
class PcStatusPhoneTest : PcStatusGallery() {
    @Test fun phone() = render(720, 1280, "phone-pt", DeckTheme.ORIGINAL)
}

/** Draws the panel and the widget in each of their states to build/reports/tablet. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [35])
abstract class PcStatusGallery {
    internal fun render(width: Int, height: Int, name: String, theme: DeckTheme) {
        val saved = Bundle().apply {
            putString("deck_theme", theme.id)
            putBundle("pages", DeckPages(null, "Home").apply {
                create("One")
                addWidget(DeckWidget.PCLOAD)
                create("Three")
                listOf(DeckWidget.CLOCK, DeckWidget.UPTIME, DeckWidget.PCLOAD).forEach(::addWidget)
                create("Four")
                DeckWidget.entries.forEach(::addWidget)
                select(pages[0])
            }.save())
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(saved).use { controller ->
            val activity = controller.get()
            val root = activity.findViewById<ViewGroup>(android.R.id.content)
            val scroll = activity.findViewById<ScrollView>(R.id.panel_scroll)
            val small = SmallRequests()
            fun idle(millis: Long = 900) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))
            fun layout() = repeat(2) {
                root.measure(View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY),
                    View.MeasureSpec.makeMeasureSpec(height, View.MeasureSpec.EXACTLY))
                root.layout(0, 0, width, height)
                idle()
            }
            fun shot(state: String, end: Boolean = false) {
                layout()
                scroll.scrollTo(0, if (end) scroll.getChildAt(0).height else 0)
                val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
                root.draw(Canvas(bitmap))
                val file = File("build/reports/tablet").apply { mkdirs() }.resolve("pc-$name-$state.png")
                file.outputStream().use { assertTrue(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
            }
            /** The next reading, with the answer of the PC. */
            fun reading(data: String?, status: String = "ok") {
                if (!small.answer(status, data)) {
                    idle(PcStatusReader.BLOCKED_MILLIS)
                    assertTrue(small.answer(status, data))
                }
                idle()
            }
            fun tab(index: Int) {
                activity.findViewById<ViewGroup>(R.id.tabs).getChildAt(index).performClick()
                idle()
            }

            activity.findViewById<View>(R.id.place_control).performClick()
            shot("control-offline", end = true)
            activity.remote.attach(RemoteActions())
            activity.indicator.session(ReconnectSession.State.CONNECTED, R.string.wifi)
            activity.parts.forEach { it.attach(small) }
            reading(pcData())
            shot("control", end = true)
            reading(pcData(cpu = 97, memoryUsed = 15_600, diskFree = 31, battery = 8))
            shot("control-hot", end = true)
            reading(pcData(cpu = 100, battery = 100, charging = true))
            shot("control-battery", end = true)
            reading(null, "blocked")
            shot("control-blocked", end = true)

            activity.findViewById<View>(R.id.place_home).performClick()
            idle()
            for ((index, page) in listOf("one", "three", "four").withIndex()) {
                tab(index + 1)
                idle(PcStatusReader.BLOCKED_MILLIS)
                reading(pcData())
                shot("widget-$page")
            }
            tab(2)
            reading(pcData(cpu = 97, memoryUsed = 15_600))
            shot("widget-three-hot")
            reading(null, "blocked")
            shot("widget-three-blocked")
            activity.parts.forEach(PcPart::detach)
            idle()
            shot("widget-three-offline")
        }
    }
}
