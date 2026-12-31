package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.os.SystemClock
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import java.io.File
import java.time.Duration
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.android.controller.ActivityController
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog

/** The screen that the PC put together, against a queue that stands for the PC. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class ScreenViewTest {
    private val small = SmallRequests()
    private lateinit var controller: ActivityController<MainActivity>
    private val activity get() = controller.get()

    private fun use(test: () -> Unit) = Robolectric.buildActivity(MainActivity::class.java).setup().use {
        controller = it
        test()
    }

    private fun idle(millis: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    private fun connect() {
        activity.remote.attach(RemoteActions())
        activity.screenView.attach(small)
        idle()
    }

    private fun DevCall<*>.answer(status: String, data: String? = null) {
        val sent = encode().decodeToString()
        fun value(name: String) = Regex("\"$name\":\"([^\"]*)\"").find(sent)!!.groupValues[1]
        requireNotNull(decode(("""{"version":1,"type":"${value("type")}_ack","requestId":"${value("requestId")}",""" +
            """"status":"$status"""" + data?.let { ""","data":$it""" }.orEmpty() + "}").toByteArray()))()
        idle()
    }

    private var version = 0

    /** The PC answers the waiting question about the screen with these pages. */
    private fun show(vararg pages: ScreenPage) {
        // A test that took another question has dropped this one, so the screen asks again.
        val asked = small.take("screen_get") ?: activity.screenView.attach(small).let { small.take("screen_get") }
        requireNotNull(asked) { "The tablet did not ask." }
            .answer("ok", ScreenLayout("%016x".format(++version), pages.toList()).json().toString())
        idle(1_000)
    }

    private fun page(name: String, vararg pieces: String) = ScreenPage(name, pieces.map { ScreenPiece(it) })

    private fun text(id: Int) = activity.findViewById<TextView>(id).text.toString()
    private fun shown(id: Int) = activity.findViewById<View>(id).isShown
    private val board get() = activity.screenView.view("live:clock")!!.parent as ShardGrid

    private fun tabs(): List<ShardButton> {
        fun find(view: View): List<ShardButton> = when {
            view is ShardGrid || view.visibility != View.VISIBLE -> emptyList()
            view is ShardButton && view.form == ShardButton.Form.CHIP -> listOf(view)
            view is ViewGroup -> (0 until view.childCount).flatMap { find(view.getChildAt(it)) }
            else -> emptyList()
        }
        return find(activity.findViewById(R.id.home))
    }

    private fun chosen() = tabs().single { it.chosen }.text.toString()

    @Test fun withoutAScreenItSaysWhatToDoNext() = use {
        assertEquals("Pair with your PC", text(R.id.screen_title))
        assertEquals("Pair with the PC", text(R.id.screen_action))
        activity.tap(R.id.screen_action)
        assertTrue(ShadowAlertDialog.getLatestAlertDialog().isShowing)
        ShadowAlertDialog.getLatestAlertDialog().cancel()

        File(activity.noBackupFilesDir, "sb-host.pin").writeText("x")
        controller.recreate()
        assertEquals("Not connected", text(R.id.screen_title))
        assertEquals("Connect", text(R.id.screen_action))

        connect()
        show()
        assertEquals("Your screen is empty", text(R.id.screen_title))
        assertEquals("Put it together in ShieldBreaker on the PC.", text(R.id.screen_hint))
        assertFalse(shown(R.id.screen_action))
    }

    @Test fun asksEverySecondAndKeepsWhatItGot() = use {
        connect()
        val first = requireNotNull(small.take("screen_get"))
        assertTrue("\"known\":\"\"" in first.encode().decodeToString())
        idle(5_000)
        assertNull("One question at a time", small.take("screen_get"))
        first.answer("ok", screenOf("live:clock").json().toString())
        assertNotNull(activity.screenView.view("live:clock"))
        idle(900)
        assertNull(small.take("screen_get"))
        idle(200)
        val again = requireNotNull(small.take("screen_get"))
        assertTrue("\"known\":\"0123456789abcdef\"" in again.encode().decodeToString())
        val clock = activity.piece("live:clock")
        again.answer("same")
        assertSame(clock, activity.piece("live:clock"))
        assertEquals(screenOf("live:clock"), ScreenStore(activity.noBackupFilesDir).load())

        activity.screenView.detach()
        idle(5_000)
        assertNull(small.take("screen_get"))
    }

    @Test fun theLastScreenShowsDimmedUntilTheConnectionComesBack() {
        saveScreen("action:app.notepad", "tool:changes")
        use {
            val notepad = activity.tile("action:app.notepad")
            val changes = activity.tile("tool:changes")
            val board = notepad.parent.parent as View
            assertEquals("Notepad", notepad.text.toString())
            assertTrue(board.alpha < 1f)
            assertFalse(changes.isEnabled)
            val now = SystemClock.uptimeMillis()
            for (action in listOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_UP)) MotionEvent
                .obtain(now, now, action, changes.width / 2f, changes.height / 2f, 0)
                .let {
                    changes.dispatchTouchEvent(it)
                    it.recycle()
                }
            idle()
            assertTrue(text(R.id.action_result).startsWith("Not connected"))

            connect()
            assertEquals(1f, board.alpha)
            assertTrue(changes.isEnabled)
            assertTrue(notepad.isEnabled)
            activity.screenView.detach()
            activity.remote.detach()
            assertTrue(board.alpha < 1f)
            assertFalse(changes.isEnabled)
        }
    }

    @Test fun pagesShowAsNamesOnlyWhenThereAreSeveral() = use {
        connect()
        show(page("Code", "live:clock"))
        assertEquals(emptyList<ShardButton>(), tabs())
        show(page("Code", "live:clock"), page("Music", "action:media.next"), page("Empty"))
        assertEquals(listOf("Code", "Music", "Empty"), tabs().map { it.text.toString() })
        assertEquals("Code", chosen())
        tabs()[1].performClick()
        assertNull(activity.screenView.view("live:clock"))
        assertNotNull(activity.screenView.view("action:media.next"))

        // The PC changed the screen, and the open page is still there.
        show(page("New", "live:clock"), page("Music", "action:media.previous"))
        assertEquals("Music", chosen())
        assertNotNull(activity.screenView.view("action:media.previous"))
        show(page("New", "live:clock"), page("Other", "live:uptime"))
        assertEquals("The page in the same place", "Other", chosen())

        show(page("Empty"), page("New", "live:clock"))
        tabs()[0].performClick()
        assertEquals("This page is empty", text(R.id.screen_title))
    }

    @Test fun thePageOfTheProgramInFrontShowsAndAChoiceByHandStaysUntilAnotherProgram() = use {
        connect()
        show(page("Home", "live:clock"), page("Code", "live:uptime"), page("Music", "action:media.next"))
        activity.updateContextProfile("CODE")
        assertEquals("Code", chosen())
        tabs()[0].performClick()
        activity.updateContextProfile("Code")
        assertEquals("Home", chosen())
        activity.updateContextProfile("Music")
        assertEquals("Music", chosen())
        activity.updateContextProfile("Unknown")
        assertEquals("Music", chosen())
        tabs()[0].performClick()
        activity.updateContextProfile(null)
        activity.updateContextProfile("Music")
        assertEquals("It came to the front again", "Music", chosen())

        // Turning the tablet keeps the page that was chosen by hand.
        tabs()[1].performClick()
        controller.recreate()
        assertEquals("Code", chosen())
        activity.updateContextProfile("Music")
        assertEquals("Code", chosen())
    }

    @Test fun aChangeWaitsForTheFingerToLeave() = use {
        connect()
        show(page("Home", "live:clock"))
        val frame = activity.findViewById<View>(R.id.home)
        fun touch(action: Int) {
            val now = SystemClock.uptimeMillis()
            MotionEvent.obtain(now, now, action, 10f, 10f, 0).let {
                frame.dispatchTouchEvent(it)
                it.recycle()
            }
        }
        touch(MotionEvent.ACTION_DOWN)
        show(page("Home", "live:uptime"))
        assertNotNull(activity.screenView.view("live:clock"))
        touch(MotionEvent.ACTION_UP)
        idle()
        assertNull(activity.screenView.view("live:clock"))
        assertNotNull(activity.screenView.view("live:uptime"))
    }

    @Test fun whatTheTabletDoesNotKnowIsNotShown() = use {
        connect()
        show(page("Home", "live:clock", "tool:teleport", "action:warp.drive", "live:clock"))
        assertEquals(1, board.childCount)
    }

    @Test fun aNameOfTheOwnerComesFirstAndAScreenReaderHearsNameAndState() = use {
        connect()
        show(ScreenPage("Home", listOf(ScreenPiece("action:app.notepad", "Draft"), ScreenPiece("tool:changes", "Diff"),
            ScreenPiece("program:3ab91c5de7f20468", "Paint"), ScreenPiece("tool:docker", blocked = true))))
        assertEquals("Draft", activity.tile("action:app.notepad").text.toString())
        assertEquals("Diff, Choose a project", activity.tile("tool:changes").spoken())
        assertEquals("Paint, Opens on the PC", activity.tile("program:3ab91c5de7f20468").spoken())
        assertEquals("Docker containers, blocked on the PC", activity.tile("tool:docker").spoken())
    }

    @Test fun aBlockedPieceShowsALockAndOffersToAsk() = use {
        activity.parts.forEach { it.attach(small) }
        activity.remote.attach(RemoteActions())
        idle()
        show(ScreenPage("Home", listOf(ScreenPiece("tool:docker", blocked = true),
            ScreenPiece("action:pc.lock", blocked = true))))
        val docker = activity.tile("tool:docker")
        val lock = activity.tile("action:pc.lock")
        assertEquals(ShardButton.Mark.LOCK, docker.mark)
        assertEquals(ShardButton.Mark.LOCK, lock.mark)

        docker.performClick()
        idle()
        assertTrue(text(R.id.action_result).startsWith("Blocked · Docker containers"))
        assertEquals("Ask the PC", text(R.id.action_offer))
        activity.tap(R.id.action_offer)
        val ask = requireNotNull(small.take("grant_ask"))
        assertTrue("\"for\":\"docker.read\"" in ask.encode().decodeToString())
        ask.answer("allowed")
        assertNotEquals("Control is still to be asked", null, activity.screenView.view("tool:docker"))

        activity.screenView.granted("docker.control")
        assertEquals(ShardButton.Mark.NONE, docker.mark)
        activity.permissions.onAllowed.forEach { it("pc.lock") }
        assertEquals(ShardButton.Mark.NONE, lock.mark)

        // The PC says it too, with the next screen.
        show(ScreenPage("Home", listOf(ScreenPiece("tool:docker", blocked = true))))
        assertEquals(ShardButton.Mark.LOCK, activity.tile("tool:docker").mark)
        show(ScreenPage("Home", listOf(ScreenPiece("tool:docker"))))
        assertEquals(ShardButton.Mark.NONE, activity.tile("tool:docker").mark)
    }

    @Test fun aProgramOpensWithATapAndTheBarSaysWhatHappened() = use {
        connect()
        show(ScreenPage("Home", listOf(ScreenPiece("program:3ab91c5de7f20468", "Paint"))))
        val paint = activity.tile("program:3ab91c5de7f20468")
        for ((status, said) in listOf("opened" to "The PC is opening Paint", "unknown" to "Paint is not on the PC",
            "failed" to "The PC could not open Paint", "locked" to "The PC is locked",
            "blocked" to "Blocked · Paint")) {
            paint.performClick()
            paint.performClick()
            val call = requireNotNull(small.take("screen_open"))
            assertTrue("\"id\":\"3ab91c5de7f20468\"" in call.encode().decodeToString())
            assertNull("One at a time", small.take("screen_open"))
            call.answer(status)
            assertTrue(text(R.id.action_result), text(R.id.action_result).startsWith(said))
        }
    }

    @Test fun aToolForAProjectAsksForOneFirstAndOpensAfterTheChoice() = use {
        connect()
        val tools = DevQueue()
        val projects = ProjectRequests()
        activity.devMenu.attach(tools)
        activity.projects.attach(projects)
        show(page("Home", "tool:tests"))
        activity.tap("tool:tests")
        assertEquals(ProjectCommand.ListAvailable, projects.take())
        activity.projects.receive(ProjectReply(listOf("Notes"), null, ProjectStatus.LISTED))
        shadowOf(ShadowAlertDialog.getLatestAlertDialog()).clickOnItem(0)
        projects.take()
        assertNull(tools.take())
        activity.projects.receive(ProjectReply(listOf("Notes"), "Notes", ProjectStatus.SELECTED))
        idle()
        assertNotNull(tools.take())
        assertEquals("Notes", activity.tile("tool:tests").detail)
    }

    @Test fun closingTheListOfProjectsForgetsTheTool() = use {
        connect()
        val tools = DevQueue()
        val projects = ProjectRequests()
        activity.devMenu.attach(tools)
        activity.projects.attach(projects)
        show(page("Home", "tool:tests"))
        activity.tap("tool:tests")
        projects.take()
        activity.projects.receive(ProjectReply(listOf("Notes"), null, ProjectStatus.LISTED))
        (ShadowAlertDialog.getLatestAlertDialog() as AlertDialog).getButton(AlertDialog.BUTTON_NEGATIVE).performClick()
        idle()
        assertTrue(activity.projects.select("Notes") {})
        projects.take()
        activity.projects.receive(ProjectReply(listOf("Notes"), "Notes", ProjectStatus.SELECTED))
        idle()
        assertNull(tools.take())
    }

    @Test fun eachToolOpensFromItsPieceAndBackReturns() {
        saveScreen("tool:input", "tool:programs", "tool:agents")
        use {
            connect()
            for ((tool, id) in listOf("tool:input" to R.id.input_screen, "tool:programs" to R.id.programs_screen,
                "tool:agents" to R.id.agent_screen)) {
                activity.tap(tool)
                assertTrue(tool, shown(id))
                assertFalse(shown(R.id.home))
                @Suppress("DEPRECATION") activity.onBackPressed()
                assertTrue(shown(R.id.home))
                assertFalse(shown(id))
            }
        }
    }

    @Test fun aToolStaysOpenWhenTheTabletTurnsAndWhenTheScreenChanges() = use {
        connect()
        show(page("Home", "tool:input"))
        activity.tap("tool:input")
        // Windows, where the tests run, can't rename over a file as Android does.
        File(activity.noBackupFilesDir, ScreenStore.NAME).delete()
        show(page("Home", "live:clock"))
        assertTrue(shown(R.id.input_screen))
        controller.recreate()
        assertTrue(shown(R.id.input_screen))
        activity.tap(R.id.back_to_deck)
        assertNotNull(activity.screenView.view("live:clock"))
    }

    @Test fun aDialogOfAToolComesBackAfterTheTabletTurns() {
        saveScreen("tool:wsl")
        use {
            connect()
            activity.devMenu.attach(DevQueue())
            activity.tap("tool:wsl")
            val state = android.os.Bundle()
            activity.devMenu.show(GlassDialog(activity).setMessage("WSL"))
            controller.saveInstanceState(state)
            Robolectric.buildActivity(MainActivity::class.java).setup(state).use { turned ->
                val tools = DevQueue()
                turned.get().devMenu.attach(tools)
                idle()
                assertTrue("wsl" in requireNotNull(tools.take()).encode().decodeToString())
            }
        }
    }

    @Test fun headerShowsConnectOnlyWhileDisconnected() = use {
        assertTrue(shown(R.id.wifi))
        assertFalse(shown(R.id.deck_title))
        activity.tap(R.id.open_tools)
        assertTrue(shown(R.id.pair))
        assertTrue(shown(R.id.choose_theme))
    }

    @Test fun forgettingThePcForgetsItsScreen() {
        saveScreen("live:clock")
        use {
            activity.screenView.forget()
            assertNull(activity.screenView.view("live:clock"))
            assertEquals(ScreenLayout(), ScreenStore(RuntimeEnvironment.getApplication().noBackupFilesDir).load())
        }
    }
}
