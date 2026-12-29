package io.github.mattcarneiiro.shieldbreaker

import android.graphics.Bitmap
import android.graphics.Canvas
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.TextView
import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [35])
class TabletLayoutTest {
    // Check the full display and a viewport shortened by 72 dp for system bars.
    @Test
    @Config(qualifiers = "w600dp-h960dp-port-xhdpi")
    fun portrait() = render(1200, 1920, "portrait")

    @Test
    @Config(qualifiers = "w960dp-h600dp-land-xhdpi")
    fun landscape() = render(1920, 1200, "landscape")

    @Test
    @Config(qualifiers = "w600dp-h960dp-port-xhdpi")
    fun portraitWithBars() = render(1200, 1776, "portrait-bars")

    @Test
    @Config(qualifiers = "w960dp-h600dp-land-xhdpi")
    fun landscapeWithBars() = render(1920, 1056, "landscape-bars")

    private fun render(width: Int, height: Int, name: String) {
        render(width, height, name, true)
        render(width, height, "local-$name", false)
    }

    private fun render(width: Int, height: Int, name: String, connected: Boolean) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val root = activity.findViewById<ViewGroup>(android.R.id.content).getChildAt(0) as ViewGroup
            activity.findViewById<View>(R.id.open_touch).performClick()
            repeat(3) { activity.findViewById<View>(R.id.triangle).performClick() }
            activity.findViewById<View>(R.id.cross).performClick()
            activity.findViewById<View>(R.id.back_to_deck).performClick()
            val header = root.findViewById<TextView>(R.id.connection)
            val indicator = ConnectionIndicator(header, root.findViewById(R.id.check_result))
            if (name.endsWith("-bars")) root.findViewById<View>(R.id.fullscreen).performClick()
            val wifi = width > height
            if (connected) {
                indicator.session(ReconnectSession.State.CONNECTED, if (wifi) R.string.wifi else R.string.usb)
                indicator.snapshot(HostSnapshot(if (wifi) Transport.WIFI else Transport.USB, 754))
                val remote = RemotePanel(activity)
                remote.attach(RemoteActions())
                root.findViewById<View>(R.id.increment_pc).performClick()
                remote.complete(if (name.endsWith("-bars")) ActionFeedback(ActionStatus.DENIED)
                    else ActionFeedback(ActionStatus.EXECUTED, 2))
                root.findViewById<TextView>(R.id.wifi).setText(R.string.disconnect)
            }
            fun layout() {
                root.measure(
                    View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY),
                    View.MeasureSpec.makeMeasureSpec(height, View.MeasureSpec.EXACTLY)
                )
                root.layout(0, 0, width, height)
                val contentHeight = root.getChildAt(0).height
                assertTrue("Content height $contentHeight exceeds $height", contentHeight <= height)
            }
            layout()
            assertEquals(1, header.lineCount)
            if (connected) {
                val feedback = root.findViewById<TextView>(R.id.action_result)
                assertTrue(feedback.lineCount in 2..3)
                assertTrue(feedback.layout.height <= feedback.height - feedback.paddingTop - feedback.paddingBottom)
            }
            assertEquals(1, root.findViewById<TextView>(R.id.check_result).lineCount)
            val panel = root.findViewById<LinearLayout>(R.id.test_panel)
            assertEquals(if (width > height) LinearLayout.HORIZONTAL else LinearLayout.VERTICAL, panel.orientation)
            val minSize = 48 * activity.resources.displayMetrics.density
            fun visible(id: Int) {
                val button = root.findViewById<View>(id)
                if (button is TextView) assertEquals(1, button.lineCount)
                assertTrue(button.width >= minSize && button.height >= minSize)
                val bounds = android.graphics.Rect()
                assertTrue(button.getGlobalVisibleRect(bounds))
                assertEquals(button.width, bounds.width())
                assertEquals(button.height, bounds.height())
            }
            listOf(R.id.increment_pc, R.id.reset_pc_counter, R.id.open_touch, R.id.open_tools,
                R.id.wifi, R.id.fullscreen).forEach(::visible)
            val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
            bitmap.eraseColor(activity.getColor(R.color.canvas))
            root.draw(Canvas(bitmap))
            val output = File("build/reports/tablet")
            output.mkdirs()
            val file = File(output, "$name.png")
            file.outputStream().use { assertTrue(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
            root.findViewById<View>(R.id.open_tools).performClick()
            layout()
            listOf(R.id.test_usb, R.id.identify, R.id.pair, R.id.pc_address, R.id.verify, R.id.back_to_deck).forEach(::visible)
            root.findViewById<View>(R.id.back_to_deck).performClick()
            root.findViewById<View>(R.id.open_touch).performClick()
            layout()
            Pad.entries.forEach { visible(it.viewId) }
            val bounds = android.graphics.Rect()
            assertTrue(root.findViewById<View>(R.id.cross).getGlobalVisibleRect(bounds))
            assertTrue(height - bounds.bottom < 32 * activity.resources.displayMetrics.density)
        }
    }
}
