package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Rect
import android.os.Bundle
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import java.io.File
import org.junit.Assert.assertEquals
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
@Config(qualifiers = "w960dp-h600dp-land-xhdpi")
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

private val LONG_NAMES = listOf("Quarterly report 2026 final.xlsx", "sync_photos_to_external_drive")

/** Draws every screen in both positions and both themes to build/reports/tablet and checks what can be touched. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [35])
abstract class TabletGallery {
    private val portuguese get() = RuntimeEnvironment.getApplication().resources.configuration.locales[0].language == "pt"

    // Texts that a Portuguese gallery drew with a part missing, all of them at once.
    private val cuts = mutableListOf<String>()

    private val names get() = listOf(
        (if (portuguese) "Bloco de Notas" else "Notepad") to RemoteAction.OPEN_NOTEPAD,
        (if (portuguese) "Localizar na página" else "Find in page") to RemoteAction.FIND,
        (if (portuguese) "Relatórios" else "Reports") to RemoteAction.OPEN_TARGET_1,
        (if (portuguese) "Backup noturno" else "Night backup of the PC") to RemoteAction.RUN_SCRIPT_2,
        (if (portuguese) "Começar o dia" else "Start the day") to RemoteAction.RUN_MACRO_1,
        (if (portuguese) "Contador do PC +1" else "PC counter +1") to RemoteAction.INCREMENT)

    internal fun render(width: Int, height: Int, name: String, theme: DeckTheme) {
        val saved = Bundle().apply {
            putString("deck_theme", theme.id)
            putBundle("pages", DeckPages(null, if (portuguese) "Início" else "Home").apply {
                create(if (portuguese) "Trabalho" else "Work")
                names.forEach { (label, action) -> assertTrue(saveButton(null, label, action)) }
                DeckWidget.entries.forEach(::addWidget)
                create(if (portuguese) "Live e música" else "Stream and music")
                select(pages[0])
            }.save())
        }
        Robolectric.buildActivity(MainActivity::class.java).setup(saved).use { controller ->
            val activity = controller.get()
            val root = activity.findViewById<ViewGroup>(android.R.id.content)
            val dp = activity.resources.displayMetrics.density
            fun idle() = shadowOf(Looper.getMainLooper()).idleFor(java.time.Duration.ofMillis(450))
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
                val file = File("build/reports/tablet").apply { mkdirs() }.resolve("$name-$state.png")
                file.outputStream().use { assertTrue(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }
                if (over == null) touchable(root, dp)
                if (portuguese) whole(state, over?.window?.decorView ?: root)
            }
            fun dialog(state: String, open: () -> Unit) {
                open()
                val shown = ShadowAlertDialog.getLatestAlertDialog()
                assertTrue(state, shown.isShowing)
                shot(state, shown)
                shown.dismiss()
                idle()
            }
            /** The PC answers the question that the tablet asked last. */
            fun answer(queue: DevQueue, data: String) {
                val call = requireNotNull(queue.take())
                val sent = call.encode().decodeToString()
                fun value(name: String) = Regex("\"$name\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
                requireNotNull(call.decode(("""{"version":1,"type":"${value("type")}_ack",""" +
                    """"requestId":"${value("requestId")}","status":"ok","data":$data}""").toByteArray()))()
                idle()
            }

            /** The PC answers the oldest question about the volume. */
            val small = SmallRequests()
            fun volume(status: String, data: String = "") {
                val call = requireNotNull(small.take())
                val sent = call.encode().decodeToString()
                fun value(name: String) = Regex("\"$name\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
                requireNotNull(call.decode(("""{"version":1,"type":"${value("type")}_ack",""" +
                    """"requestId":"${value("requestId")}","status":"$status"$data}""").toByteArray()))()
                idle()
            }

            shot("home-offline")
            click(R.id.open_tools)
            shot("settings-offline")
            click(R.id.back_to_deck)
            click(R.id.place_projects)
            shot("projects-offline")
            click(R.id.place_agents)
            shot("agents-offline")
            click(R.id.place_home)
            dialog("dialog-connect") { root.findViewById<View>(R.id.wifi).performClick() }

            val tools = DevQueue()
            val news = DevQueue()
            if (portuguese) {
                click(R.id.open_tools)
                dialog("dialog-pairing") { root.findViewById<View>(R.id.pair).performClick() }
                dialog("dialog-layout") { root.findViewById<View>(R.id.layout_file).performClick() }
                click(R.id.back_to_deck)
                click(R.id.place_add)
                shot("add-offline")
                click(R.id.place_home)
            }

            activity.indicator.session(ReconnectSession.State.CONNECTING, R.string.usb)
            shot("home-connecting")
            val actions = RemoteActions()
            activity.remote.attach(actions)
            val questions = ProjectRequests()
            activity.projects.attach(questions)
            activity.devMenu.attach(tools)
            activity.notices.attach(news)
            activity.volume.attach(small)
            volume("ok", ""","data":{"level":64,"muted":false}""")
            activity.indicator.session(ReconnectSession.State.CONNECTED, if (width > height) R.string.wifi else R.string.usb)
            activity.indicator.snapshot(HostSnapshot(Transport.USB, 754))
            root.findViewById<TextView>(R.id.wifi).setText(R.string.disconnect)
            answer(news, """{"cursor":"aaaaaaaa:0","notices":[],"skipped":false}""")
            shot("home-new")
            assertTrue(activity.projects.select("ShieldBreaker") {})
            questions.take()
            activity.projects.receive(ProjectReply(listOf("ShieldBreaker", "Notes"), "ShieldBreaker", ProjectStatus.SELECTED))
            activity.projects.receiveGit(GitStatusReply(GitStatusCode.OK, GitSummary("ShieldBreaker", "feature/visual-identity",
                false, 2, 3, 1, 0)))
            shot("home")
            assertEquals(1, root.findViewById<TextView>(R.id.connection).lineCount)
            if (portuguese) dialog("dialog-git") {
                val git = GitStatusReply(GitStatusCode.OK, GitSummary("ShieldBreaker", "feature/visual-identity",
                    false, 2, 3, 1, 0))
                // A quiet question that is still open would be answered first, without a dialog.
                questions.take()
                activity.projects.receiveGit(git)
                activity.projects.showGitStatus()
                questions.take()
                activity.projects.receiveGit(git)
                idle()
            }
            root.findViewById<ViewGroup>(R.id.tabs).getChildAt(1).performClick()
            shot("page")
            click(R.id.edit_page)
            shot("page-edit")
            dialog("dialog-button") {
                root.findViewById<ViewGroup>(R.id.custom_controls).getChildAt(3).performClick()
            }
            click(R.id.edit_page)
            dialog("dialog-pages") { root.findViewById<View>(R.id.pages).performClick() }
            root.findViewById<ViewGroup>(R.id.tabs).getChildAt(2).performClick()
            shot("page-empty")
            // The PC says what is in its slots.
            val pc = SmallRequests()
            val slots = activity.parts.filterIsInstance<PcSlots>().single()
            slots.attach(pc)
            fun filled(list: String) {
                val call = requireNotNull(pc.take())
                val id = Regex("\"requestId\":\"([^\"]+)\"").find(call.encode().decodeToString())!!.groupValues[1]
                requireNotNull(call.decode(("""{"version":1,"type":"slots_list_ack","requestId":"$id","status":"ok",""" +
                    """"data":{"slots":[$list]}}""").toByteArray()))()
                idle()
            }
            filled("""{"id":"open.slot1","name":"Reports"},{"id":"open.slot2","name":"${LONG_NAMES[0]}"},""" +
                """{"id":"open.slot3"},{"id":"script.slot1","name":"${LONG_NAMES[1]}"},""" +
                """{"id":"script.slot2","name":"backup"},{"id":"macro.slot1","name":"Start the day"},""" +
                """{"id":"macro.slot2","name":"Modo gravação"}""")
            click(R.id.place_home)
            root.findViewById<ViewGroup>(R.id.tabs).getChildAt(1).performClick()
            dialog("dialog-button-slots") { activity.tiles.getChildAt(2).performLongClick() }
            click(R.id.place_control)
            shot("control")
            dialog("dialog-sleep") {
                root.findViewById<View>(R.id.control_groups).findViewWithTag<View>(RemoteAction.PC_SLEEP).performClick()
            }
            click(R.id.control_input)
            val input = InputQueue()
            activity.input.attach(input)
            activity.input.field.setText("Olá! Esta nota foi escrita no tablet.")
            shot("input")
            click(R.id.back_to_deck)
            val programs = SmallRequests()
            fun program(number: Int, name: String) = """{"id":"%016x","name":"$name"}""".format(number)
            val found = listOf("Bloco de Notas", "Calculadora", "Câmera", "Configurações", "Editor de registro",
                "Ferramenta de Captura", "Fotos", "Gerenciador de Tarefas", "Microsoft Edge", "Painel de Controle",
                "Prompt de Comando", "Visual Studio Installer - A program with a very long name (2)", "Windows Terminal") +
                List(60) { "Programa %02d".format(it) }
            fun listed(status: String, data: String? = null) {
                val call = requireNotNull(programs.take())
                val sent = call.encode().decodeToString()
                fun value(name: String) = Regex("\"$name\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
                requireNotNull(call.decode(("""{"version":1,"type":"${value("type")}_ack",""" +
                    """"requestId":"${value("requestId")}","status":"$status"""" +
                    (if (data == null) "}" else ""","data":$data}""")).toByteArray()))()
                idle()
            }
            activity.getSharedPreferences("programs", android.content.Context.MODE_PRIVATE).edit()
                .putString("%016x".format(1), "Calculadora").putString("%016x".format(8), "Microsoft Edge")
                .putString("%016x".format(999), "Old game").apply()
            activity.programs.attach(programs)
            click(R.id.control_programs)
            shot("programs-loading")
            listed("ok", """{"version":"aaaaaaaaaaaaaaaa","total":${found.size},"from":0,"programs":[""" +
                found.mapIndexed(::program).joinToString(",") + "]}")
            shot("programs")
            activity.programs.field.setText("co")
            shot("programs-search")
            activity.programs.field.setText("nothing like this")
            shot("programs-no-match")
            activity.programs.field.setText("")
            click(R.id.back_to_deck)
            click(R.id.control_programs)
            listed("blocked")
            shot("programs-blocked")
            click(R.id.back_to_deck)
            shot("control-programs-blocked")
            activity.programs.detach()
            click(R.id.control_programs)
            shot("programs-offline")
            click(R.id.back_to_deck)
            activity.remote.update(setOf(RemoteAction.MEDIA_PLAY_PAUSE, RemoteAction.OPEN_NOTEPAD, RemoteAction.OPEN_TARGET_1))
            root.findViewById<ControllerView>(R.id.control_pad).keys.last().first.performClick()
            activity.remote.complete(requireNotNull(actions.processNext(0) { ProbeReply(feedback = ActionFeedback(ActionStatus.DENIED)) }))
            idle()
            activity.volume.attach(small)
            volume("blocked")
            shot("control-blocked")
            activity.remote.update(RemoteAction.entries.toSet())
            root.findViewById<ControllerView>(R.id.control_pad).keys.last().first.performClick()
            activity.remote.complete(requireNotNull(actions.processNext(0) { ProbeReply(feedback = ActionFeedback(ActionStatus.EXECUTED)) }))
            shadowOf(Looper.getMainLooper()).idleFor(java.time.Duration.ofMillis(300))
            activity.volume.attach(small)
            volume("ok", ""","data":{"level":35,"muted":true}""")
            shot("control-done")
            click(R.id.place_add)
            shot("add")
            slots.ask()
            filled("")
            shot("add-empty")
            click(R.id.place_control)
            shot("control-empty")
            click(R.id.place_home)
            root.findViewById<ViewGroup>(R.id.tabs).getChildAt(1).performClick()
            activity.tiles.getChildAt(2).performClick()
            shot("page-empty-slot")
            click(R.id.place_projects)
            shot("projects")
            click(R.id.place_agents)
            fun session(id: Int, project: String, agent: String, title: String, state: String) =
                """{"project":"$project","agent":"$agent","title":"$title",""" +
                    """"session":{"id":$id,"state":"$state","lastTurn":null,"seconds":${id * 200}}}"""
            answer(tools, """{"sessions":[${session(1, "ShieldBreaker", "Codex", "Write the tests of the layout", "waiting")},""" +
                session(2, "Notes", "Claude Code", "Sort the notes of the last month by subject", "working") + "," +
                session(3, "ShieldBreaker", "Codex", "Fix the build", "idle") + """],"running":3,"limit":4,"truncated":false}""")
            shot("agents")
            shadowOf(Looper.getMainLooper()).idleFor(java.time.Duration.ofMillis(AgentNotices.ASK_MILLIS))
            answer(news, """{"cursor":"aaaaaaaa:1","notices":[{"kind":"waiting","agent":"Codex",""" +
                """"project":"ShieldBreaker","session":1}],"skipped":false}""")
            shot("agents-notice")
            click(R.id.place_home)
            shot("home-notice")
            click(R.id.agent_notice_close)
            click(R.id.open_tools)
            shot("settings")
            dialog("dialog-theme") { root.findViewById<View>(R.id.choose_theme).performClick() }
            click(R.id.open_touch)
            repeat(3) { root.findViewById<View>(R.id.triangle).performClick() }
            shot("touch")
            val bounds = Rect()
            assertTrue(root.findViewById<View>(R.id.cross).getGlobalVisibleRect(bounds))
            assertEquals(root.findViewById<View>(R.id.cross).height, bounds.height())
            assertEquals(emptyList<String>(), cuts)
        }
    }

    /** No text of the app ends in an ellipsis and no button of a dialog needs a third line. */
    private fun whole(state: String, view: View) {
        // The name of a file of the user can have any length.
        if (view.visibility != View.VISIBLE || view is TextView && LONG_NAMES.any { it in view.text }) return
        if (view is ShardButton) for (name in listOf("title", "note")) {
            val field = ShardButton::class.java.getDeclaredField(name).apply { isAccessible = true }
            val drawn = field.get(view) as android.text.Layout? ?: continue
            if (cut(drawn)) cuts += "$state: $name of ${view.text} is cut"
            if (broken(drawn)) cuts += "$state: $name of ${view.text} breaks a word"
        } else if (view is TextView) view.layout?.let { drawn ->
            if (cut(drawn)) cuts += "$state: ${view.text} is cut"
            if (view is android.widget.Button && drawn.lineCount > 2) cuts += "$state: ${view.text} has ${drawn.lineCount} lines"
            if (view is android.widget.Button && broken(drawn)) cuts += "$state: ${view.text} breaks a word"
        }
        if (view is ViewGroup) for (i in 0 until view.childCount) whole(state, view.getChildAt(i))
    }

    private fun cut(drawn: android.text.Layout) = (0 until drawn.lineCount).any { drawn.getEllipsisCount(it) > 0 }

    private fun broken(drawn: android.text.Layout) = (0 until drawn.lineCount - 1).any {
        val last = drawn.text[drawn.getLineEnd(it) - 1]
        !last.isWhitespace() && last !in "-/"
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
