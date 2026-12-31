package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Looper
import android.text.Layout
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import java.io.File
import java.time.Duration
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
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

@Config(qualifiers = "w600dp-h960dp-port-xhdpi")
class TabletPortraitTest : TabletGallery() {
    @Test fun portrait() = render(1200, 1920, "portrait", DeckTheme.ORIGINAL)
}

@Config(qualifiers = "w960dp-h600dp-land-xhdpi")
class TabletLandscapeTest : TabletGallery() {
    @Test fun landscape() = render(1920, 1200, "landscape", DeckTheme.ORIGINAL)
}

@Config(qualifiers = "w600dp-h960dp-port-xhdpi")
class TabletPortraitContrastTest : TabletGallery() {
    @Test fun portraitContrast() = render(1200, 1920, "portrait-contrast", DeckTheme.HIGH_CONTRAST)
}

// The viewport is shorter by 72 dp for the system bars.
@Config(qualifiers = "w960dp-h528dp-land-xhdpi")
class TabletLandscapeContrastTest : TabletGallery() {
    @Test fun landscapeContrast() = render(1920, 1056, "landscape-contrast", DeckTheme.HIGH_CONTRAST)
}

// Portuguese is longer, so these also fail on any text that is cut.
@Config(qualifiers = "pt-rBR-w600dp-h960dp-port-xhdpi")
class TabletPortraitPortugueseTest : TabletGallery() {
    @Test fun portraitPortuguese() = render(1200, 1920, "portrait-pt", DeckTheme.ORIGINAL)
}

@Config(qualifiers = "pt-rBR-w960dp-h600dp-land-xhdpi")
class TabletLandscapePortugueseTest : TabletGallery() {
    @Test fun landscapePortuguese() = render(1920, 1200, "landscape-pt", DeckTheme.ORIGINAL)
}

/** Draws the screen in both positions and both themes to build/reports/tablet and checks what can be touched. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [35])
abstract class TabletGallery {
    private val portuguese get() = RuntimeEnvironment.getApplication().resources.configuration.locales[0].language == "pt"

    // Texts that were drawn with a part missing, all of them at once.
    private val cuts = mutableListOf<String>()

    private fun program(number: Int, name: String) = ScreenPiece("program:%016x".format(number), name)

    private val editor get() = program(1, "Visual Studio Code")

    /** The pieces that a PC could put together. */
    private fun screens(): List<Pair<String, List<ScreenPiece>>> {
        fun words(en: String, pt: String) = if (portuguese) pt else en
        val music = program(2, "Spotify")
        val browser = program(3, "Microsoft Edge")
        val notes = ScreenPiece("action:app.notepad")
        val five = listOf(editor, ScreenPiece("tool:changes"), ScreenPiece("tool:agents"), ScreenPiece("tool:volume"),
            ScreenPiece("action:pc.sleep", blocked = true))
        val twelve = five + listOf(browser, music, ScreenPiece("live:clock"), ScreenPiece("action:media.playpause"),
            ScreenPiece("tool:input"), ScreenPiece("tool:docker", blocked = true), ScreenPiece("live:pc"))
        val twentyFour = twelve + listOf(notes, ScreenPiece("tool:programs"), ScreenPiece("tool:project"),
            ScreenPiece("tool:vscode"), ScreenPiece("tool:tests"), ScreenPiece("tool:builds"),
            ScreenPiece("action:open.slot1", words("Monthly reports of the company", "Relatórios mensais da empresa")),
            ScreenPiece("action:script.slot1", "sync_photos_to_external_drive"),
            program(4, "Visual Studio Installer - A program with a very long name (2)"), ScreenPiece("live:uptime"),
            ScreenPiece("live:connection"), ScreenPiece("tool:logs"))
        return listOf(
            "1-program" to listOf(editor),
            "2" to listOf(editor, music),
            "3" to listOf(editor, ScreenPiece("tool:volume"), ScreenPiece("tool:agents")),
            "5" to five,
            "12" to twelve,
            "24" to twentyFour,
            "keys" to listOf("media.previous", "media.playpause", "media.next", "media.mute", "pc.lock", "pc.desktop",
                "pc.taskview", "pc.screenshot").map { ScreenPiece("action:$it") },
            "1-action" to listOf(ScreenPiece("action:pc.lock")),
            "1-volume" to listOf(ScreenPiece("tool:volume")),
            "1-clock" to listOf(ScreenPiece("live:clock")),
            "1-connection" to listOf(ScreenPiece("live:connection")),
            "1-uptime" to listOf(ScreenPiece("live:uptime")),
            "1-pc" to listOf(ScreenPiece("live:pc")),
            "1-project" to listOf(ScreenPiece("tool:project")),
            "1-locked" to listOf(ScreenPiece("tool:docker", blocked = true)),
            "live" to listOf(ScreenPiece("live:clock"), ScreenPiece("live:pc"), ScreenPiece("tool:volume"),
                ScreenPiece("live:uptime"), ScreenPiece("live:connection")))
    }

    internal fun render(width: Int, height: Int, name: String, theme: DeckTheme) {
        DeckTheme.save(RuntimeEnvironment.getApplication(), theme)
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val root = activity.findViewById<ViewGroup>(android.R.id.content)
            val dp = activity.resources.displayMetrics.density
            fun idle(millis: Long = 450) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))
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
                val file = File("build/reports/tablet").apply { mkdirs() }.resolve("$name-$state.png")
                file.outputStream().use { assertTrue(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
                if (over == null) {
                    touchable(root, dp)
                    whole(state, root)
                }
            }

            shot("unpaired")
            activity.findViewById<View>(R.id.open_tools).performClick()
            shot("settings")
            activity.findViewById<View>(R.id.back_to_deck).performClick()

            val small = SmallRequests()
            var layoutNow = ScreenLayout()
            var version = 0
            fun answer(call: DevCall<*>) {
                val sent = call.encode().decodeToString()
                fun value(key: String) = Regex("\"$key\":\"([^\"]*)\"").find(sent)?.groupValues?.get(1)
                val type = value("type")!!
                val (status, data) = when (type) {
                    "screen_get" -> if (value("known") == layoutNow.version) "same" to null
                        else "ok" to layoutNow.json().toString()
                    "audio_state" -> "ok" to """{"level":64,"muted":false}"""
                    "pc_status" -> "ok" to pcData(battery = 76, charging = true)
                    else -> return
                }
                requireNotNull(call.decode(("""{"version":1,"type":"${type}_ack","requestId":"${value("requestId")}",""" +
                    """"status":"$status"""" + data?.let { ""","data":$it""" }.orEmpty() + "}").toByteArray()))()
            }
            /** The PC answers what the tablet asked, a few times, as a second and a half pass. */
            fun serve() = repeat(3) {
                generateSequence { small.take() }.toList().forEach(::answer)
                idle(500)
            }
            fun put(vararg pages: Pair<String, List<ScreenPiece>>) {
                layoutNow = ScreenLayout("%016x".format(++version), pages.map { ScreenPage(it.first, it.second) })
                serve()
            }

            activity.indicator.session(ReconnectSession.State.CONNECTING, R.string.usb)
            val actions = RemoteActions()
            activity.remote.attach(actions)
            val projects = ProjectRequests()
            activity.projects.attach(projects)
            activity.devMenu.attach(DevQueue())
            activity.indicator.session(ReconnectSession.State.CONNECTED, if (width > height) R.string.wifi else R.string.usb)
            activity.indicator.snapshot(HostSnapshot(Transport.USB, 93_784))
            activity.parts.forEach { it.attach(small) }
            activity.findViewById<TextView>(R.id.wifi).setText(R.string.disconnect)
            put()
            shot("empty")
            assertTrue(activity.projects.select("ShieldBreaker") {})
            projects.take()
            activity.projects.receive(ProjectReply(listOf("ShieldBreaker"), "ShieldBreaker", ProjectStatus.SELECTED))
            activity.projects.receiveGit(GitStatusReply(GitStatusCode.OK,
                GitSummary("ShieldBreaker", "main", false, 2, 3, 1, 0)))

            val home = if (portuguese) "Início" else "Home"
            for ((state, pieces) in screens()) {
                put(home to pieces)
                shot(state)
                for (piece in pieces) assertNotNull("$state ${piece.id}", activity.screenView.view(piece.id))
                noHoles(state, activity, pieces, dp)
            }
            put(home to listOf(editor, ScreenPiece("tool:changes")),
                (if (portuguese) "Música e live" else "Music and stream") to listOf(ScreenPiece("action:media.next")),
                (if (portuguese) "Trabalho" else "Work") to emptyList())
            shot("pages")

            put(home to screens().first { it.first == "5" }.second)
            activity.tap("action:pc.sleep")
            shot("locked-bar")
            assertEquals(View.VISIBLE, activity.findViewById<View>(R.id.action_offer).visibility)
            activity.tap(R.id.action_result)

            activity.screenView.detach()
            activity.remote.detach()
            activity.volume.detach()
            activity.indicator.session(ReconnectSession.State.RETRYING, null)
            activity.findViewById<TextView>(R.id.wifi).setText(R.string.connect)
            shot("offline")

            activity.findViewById<View>(R.id.open_tools).performClick()
            activity.findViewById<View>(R.id.choose_theme).performClick()
            shot("dialog-theme", ShadowAlertDialog.getLatestAlertDialog())
            assertEquals(emptyList<String>(), cuts)
        }
    }

    /** Every row of pieces goes from one side to the other, and no piece is lower than a finger needs. */
    private fun noHoles(state: String, activity: MainActivity, pieces: List<ScreenPiece>, dp: Float) {
        val views = pieces.map { activity.piece(it.id) }
        val grid = views.first().parent as ViewGroup
        for ((top, row) in views.groupBy { it.top }) {
            assertEquals("$state at $top: from the left", 0, row.minOf { it.left })
            // Slanted seams round to whole pixels.
            assertTrue("$state at $top: to the right", grid.width - row.maxOf { it.right } in 0..1)
            for (view in row) assertTrue("$state: ${view.height}", view.height >= 72 * dp - 1)
        }
        val scroll = grid.parent as View
        if (grid.height <= scroll.height) assertTrue("$state leaves room below: ${grid.height} of ${scroll.height}",
            scroll.height - grid.height < 3 * dp)
    }

    /** No text of a piece ends in an ellipsis, breaks a word or leaves its piece. */
    private fun whole(state: String, view: View) {
        if (view.visibility != View.VISIBLE) return
        // The name of a file or program of the user can have any length.
        fun any(text: CharSequence) = text.length > 25
        if (view is PieceTile) {
            val title = view.title
            if (title != null && !any(view.text)) {
                if (cut(title)) cuts += "$state: ${view.text} is cut"
                if (broken(title)) cuts += "$state: ${view.text} breaks a word"
            }
            if (title != null && title.height > view.height) cuts += "$state: ${view.text} is higher than its piece"
        } else if (view is Readout) {
            for (part in view.drawn) if (cut(part) || broken(part)) cuts += "$state: ${part.text} is cut"
            if (view.drawn.sumOf { it.height } > view.height) cuts += "$state: ${view.shown} does not fit"
        } else if (view is ShardButton) {
            for (field in listOf("title", "note")) {
                val drawn = ShardButton::class.java.getDeclaredField(field).apply { isAccessible = true }
                    .get(view) as Layout? ?: continue
                if (cut(drawn) || broken(drawn)) cuts += "$state: ${view.text} is cut"
            }
        } else if (view is TextView) view.layout?.let { if (cut(it)) cuts += "$state: ${view.text} is cut" }
        // What a piece holds must be inside of it.
        if (view is LiveTile) for (i in 0 until view.childCount) view.getChildAt(i).let {
            if (it.visibility == View.VISIBLE && (it.bottom > view.height || it.top < 0))
                cuts += "$state: ${it.javaClass.simpleName} leaves its piece ${it.top}..${it.bottom} of ${view.height}"
        }
        if (view is ViewGroup) for (i in 0 until view.childCount) whole(state, view.getChildAt(i))
    }

    private fun cut(drawn: Layout) = (0 until drawn.lineCount).any { drawn.getEllipsisCount(it) > 0 }

    private fun broken(drawn: Layout) = (0 until drawn.lineCount - 1).any {
        val last = drawn.text[drawn.getLineEnd(it) - 1]
        !last.isWhitespace() && last !in "-/_"
    }

    /** Every control on the screen has room for a finger. */
    private fun touchable(view: View, dp: Float) {
        if (view.visibility != View.VISIBLE) return
        if (view.isClickable && view !is ViewGroup && view.id != R.id.action_result) {
            val what = view.contentDescription ?: (view as? TextView)?.text ?: view.id
            assertTrue("$what is ${view.width}x${view.height}", view.width >= 48 * dp - 1 && view.height >= 48 * dp - 1)
        }
        if (view is ViewGroup) for (i in 0 until view.childCount) touchable(view.getChildAt(i), dp)
    }
}
