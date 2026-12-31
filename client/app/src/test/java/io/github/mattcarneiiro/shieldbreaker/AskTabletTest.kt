package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import java.io.File
import java.time.Duration
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowAlertDialog

// Portuguese in one theme, because its words are longer, and English in the other.
@Config(qualifiers = "w600dp-h960dp-port-xhdpi")
class AskTabletPortraitTest : AskGallery() {
    @Config(qualifiers = "pt-rBR-w600dp-h960dp-port-xhdpi")
    @Test fun portuguese() = render(1200, 1920, "portrait-pt", DeckTheme.ORIGINAL)

    @Test fun contrast() = render(1200, 1920, "portrait-contrast", DeckTheme.HIGH_CONTRAST)
}

@Config(qualifiers = "w960dp-h600dp-land-xhdpi")
class AskTabletLandscapeTest : AskGallery() {
    @Config(qualifiers = "pt-rBR-w960dp-h600dp-land-xhdpi")
    @Test fun portuguese() = render(1920, 1200, "landscape-pt", DeckTheme.ORIGINAL)

    @Test fun contrast() = render(1920, 1056, "landscape-contrast", DeckTheme.HIGH_CONTRAST)
}

/** Draws each state of a question to the PC to build/reports/tablet and checks that the bar keeps its button. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [35])
abstract class AskGallery {
    internal fun render(width: Int, height: Int, name: String, theme: DeckTheme) {
        DeckTheme.save(RuntimeEnvironment.getApplication(), theme)
        saveScreen("action:media.volumeup", "action:app.notepad", "tool:input", "tool:docker", "live:clock")
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val root = activity.findViewById<ViewGroup>(android.R.id.content)
            val dp = activity.resources.displayMetrics.density
            val bar = activity.findViewById<TextView>(R.id.action_result)
            val offer = activity.findViewById<ShardButton>(R.id.action_offer)
            fun idle(millis: Long = 450) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))
            fun click(id: Int) {
                root.findViewById<View>(id).performClick()
                idle()
            }
            fun layout() {
                repeat(2) {
                    root.measure(View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY),
                        View.MeasureSpec.makeMeasureSpec(height, View.MeasureSpec.EXACTLY))
                    root.layout(0, 0, width, height)
                    idle()
                }
            }
            fun shot(state: String, over: AlertDialog? = null) {
                layout()
                val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
                val canvas = Canvas(bitmap)
                root.draw(canvas)
                over?.let {
                    canvas.drawColor(0xB8000000.toInt())
                    val panel = it.window!!.decorView
                    val wide = it.window!!.attributes.width.takeIf { w -> w > 0 } ?: (width * 9 / 10)
                    panel.measure(View.MeasureSpec.makeMeasureSpec(wide, View.MeasureSpec.EXACTLY),
                        View.MeasureSpec.makeMeasureSpec(height * 95 / 100, View.MeasureSpec.AT_MOST))
                    panel.layout(0, 0, panel.measuredWidth, panel.measuredHeight)
                    canvas.translate((width - panel.width) / 2f, (height - panel.height) / 2f)
                    panel.draw(canvas)
                }
                val file = File("build/reports/tablet").apply { mkdirs() }.resolve("ask-$name-$state.png")
                file.outputStream().use { assertTrue(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
                if (over == null && offer.visibility == View.VISIBLE) {
                    assertTrue("${offer.width}x${offer.height}", offer.width >= 48 * dp - 1 && offer.height >= 48 * dp - 1)
                    assertTrue("The button lies on the bar", offer.top >= bar.top && offer.bottom <= bar.bottom &&
                        offer.right <= bar.right && offer.left >= bar.right - bar.paddingRight)
                }
            }
            val small = SmallRequests()
            fun answer(status: String) {
                val call = requireNotNull(small.take("grant_ask"))
                val sent = call.encode().decodeToString()
                fun value(key: String) = Regex("\"$key\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
                requireNotNull(call.decode(("""{"version":1,"type":"grant_ask_ack",""" +
                    """"requestId":"${value("requestId")}","status":"$status"}""").toByteArray()))()
                idle()
            }

            val actions = RemoteActions()
            activity.remote.attach(actions)
            val input = InputQueue()
            activity.input.attach(input)
            activity.parts.forEach { it.attach(small) }
            val tools = DevQueue()
            activity.devMenu.attach(tools)
            activity.indicator.session(ReconnectSession.State.CONNECTED, R.string.usb)

            activity.remote.update(emptySet())
            activity.tap("action:media.volumeup")
            activity.remote.complete(requireNotNull(actions.processNext(0) {
                ProbeReply(feedback = ActionFeedback(ActionStatus.DENIED))
            }))
            idle()
            shot("blocked")
            offer.performClick()
            idle(700)
            shot("waiting")
            answer("allowed")
            shot("allowed")
            activity.permissions.ask("docker_list", "Docker")
            answer("declined")
            shot("declined")

            activity.tap("tool:input")
            idle()
            requireNotNull(input.take()).let { call ->
                val sent = call.encode().decodeToString()
                val id = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
                requireNotNull(call.decode(("""{"version":1,"type":"input_pointer_ack","requestId":"$id",""" +
                    """"status":"blocked"}""").toByteArray()))()
            }
            idle()
            shot("input-blocked")

            class Containers : DevRequest<String>("docker_list") {
                override fun read(status: String, data: Map<String, Any?>?) = status
            }
            activity.devMenu.submit(Containers()) {}
            requireNotNull(tools.take()).let { call ->
                val sent = call.encode().decodeToString()
                val id = Regex("\"requestId\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
                requireNotNull(call.decode(("""{"version":1,"type":"docker_list_ack","requestId":"$id",""" +
                    """"status":"blocked"}""").toByteArray()))()
            }
            idle()
            shot("dialog", ShadowAlertDialog.getLatestAlertDialog())
        }
    }
}
