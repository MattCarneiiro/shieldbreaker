package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.app.AlertDialog
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.TextView
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import org.robolectric.shadows.ShadowToast
import java.time.Duration
import java.util.UUID

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class AgentNoticesTest {
    private class Screen(
        val activity: Activity,
        val menu: DevMenu,
        val notices: AgentNotices,
        val memory: NoticeMemory,
        val banner: View
    ) {
        val text get() = banner.findViewById<TextView>(R.id.agent_notice_text).text.toString()
        val shown get() = banner.visibility == View.VISIBLE
    }

    private val id = UUID.fromString("3f8c2a91-5d47-4e06-a1b3-9c7e4d2f8a65")
    private val queue = DevQueue()
    private val background = DevQueue()
    private val dialog get() = ShadowAlertDialog.getLatestAlertDialog()

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun idle() = shadowOf(Looper.getMainLooper()).idle()

    private fun pass(millis: Long) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    private fun withScreen(memory: NoticeMemory = NoticeMemory(), projects: ProjectSelector? = null,
                           block: Screen.() -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val activity = controller.get()
            val menu = DevMenu(activity.findViewById<Button>(R.id.dev_menu), emptyList(), projects)
            menu.attach(queue)
            val notices = AgentNotices(activity, menu, memory)
            val content = activity.findViewById<ViewGroup>(android.R.id.content)
            Screen(activity, menu, notices, memory, content.getChildAt(content.childCount - 1)).block()
        }
    }

    /** Answers the queued question and returns the cursor that it asked with. */
    private fun answer(status: String = "ok", data: String? = null): String {
        val call = requireNotNull(background.take())
        val sent = call.encode().decodeToString()
        val requestId = Regex("\"requestId\":\"([0-9a-f-]+)\"").find(sent)!!.groupValues[1]
        val tail = data?.let { ",\"data\":$it" } ?: ""
        val reply = """{"version":1,"type":"agent_notices_ack","requestId":"$requestId","status":"$status"$tail}"""
        requireNotNull(call.decode(reply.toByteArray())) { reply }()
        idle()
        return Regex("\"cursor\":\"([^\"]+)\"").find(sent)!!.groupValues[1]
    }

    private fun notice(session: Int = 1, kind: String = "completed", project: String = "Demo",
                       agent: String = "Codex") =
        """{"kind":"$kind","agent":"$agent","project":"$project","session":$session}"""

    private fun listed(vararg notices: String, cursor: String = "aaaaaaaa:1") =
        """{"cursor":"$cursor","notices":[${notices.joinToString(",")}],"skipped":false}"""

    /** Connects and receives one notice after the first question. */
    private fun Screen.announce(vararg values: String) {
        notices.attach(background)
        answer(data = listed(cursor = "aaaaaaaa:0"))
        pass(AgentNotices.ASK_MILLIS)
        answer(data = listed(*values))
    }

    @Test fun theRequestMatchesTheContract() {
        val request = AgentNoticesRequest("9a1f4c2e:0", id)
        assertEquals(fixture("agent_notices").filterNot(Char::isWhitespace), request.encode().decodeToString())
        assertEquals(DevOutcome.Reply(NoticesReply.Listed("9a1f4c2e:2", listOf(
            AgentNotice(NoticeKind.COMPLETED, "Codex", "ShieldBreaker", 1),
            AgentNotice(NoticeKind.ENDED, "Codex", "ShieldBreaker", 1)
        ), false)), request.decode(fixture("agent_notices_ack").toByteArray()))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        fun decode(tail: String) = AgentNoticesRequest("new", id).decode(
            """{"version":1,"type":"agent_notices_ack","requestId":"$id",$tail}""".toByteArray())
        assertEquals(DevOutcome.Reply(NoticesReply.Off), decode(""""status":"off""""))
        assertNotNull(decode(""""status":"ok","data":${listed(notice())}"""))
        for (data in listOf(
            listed(cursor = "new"), listed(cursor = "AAAAAAAA:1"), listed(notice(kind = "other")),
            listed(notice(session = 0)), listed(notice(project = "a/b")),
            listed(*Array(33) { notice(it + 1) }), """{"cursor":"aaaaaaaa:1","notices":[]}"""
        )) assertNull(data, decode(""""status":"ok","data":$data"""))
        assertNull(decode(""""status":"ok""""))
        assertNull(decode(""""status":"off","data":{}"""))
    }

    @Test fun asksForNewOnceAndThenWithTheStoredCursor() = withScreen {
        notices.attach(background)
        assertEquals("new", answer(data = listed(cursor = "aaaaaaaa:4")))
        assertNull(background.take())
        pass(AgentNotices.ASK_MILLIS - 1)
        assertNull(background.take())
        pass(1)
        assertEquals("aaaaaaaa:4", answer(data = listed(notice(), cursor = "aaaaaaaa:5")))
        notices.detach()
        pass(AgentNotices.OFF_MILLIS)
        assertNull(background.take())
        notices.attach(background)
        assertEquals("aaaaaaaa:5", answer(data = listed(cursor = "aaaaaaaa:5")))
    }

    @Test fun aQuestionNeverOccupiesTheDevButton() = withScreen {
        notices.attach(background)
        assertTrue(menu.ready)
        assertNull(queue.take())
    }

    @Test fun asksRarelyWhileThePcRefuses() = withScreen {
        notices.attach(background)
        answer("off")
        pass(AgentNotices.OFF_MILLIS - 1)
        assertNull(background.take())
        pass(1)
        assertEquals("new", answer("blocked"))
        pass(AgentNotices.OFF_MILLIS)
        assertNotNull(background.take())
        assertFalse(shown)
    }

    @Test fun stopsAskingAHostThatClosesTheConnectionUntilTheUserDisconnects() = withScreen {
        repeat(2) {
            notices.attach(background)
            assertNotNull(background.take())
            notices.detach()
        }
        notices.attach(background)
        assertNull(background.take())
        notices.release()
        notices.attach(background)
        answer(data = listed())
        // A Host that answered once knows the question, so later losses don't count.
        repeat(3) {
            pass(AgentNotices.ASK_MILLIS)
            assertNotNull(background.take())
            notices.detach()
            notices.attach(background)
        }
    }

    @Test fun showsTheLatestNoticeAndCountsTheSessions() = withScreen {
        assertFalse(shown)
        announce(notice())
        assertTrue(shown)
        assertEquals("Codex in Demo finished.", text)
        pass(AgentNotices.ASK_MILLIS)
        answer(data = listed(notice(2, "failed", "Other", "Claude")))
        assertEquals("Claude in Other failed. 2 sessions have news.", text)
        // A new notice of the same session takes the place of the earlier one.
        pass(AgentNotices.ASK_MILLIS)
        answer(data = listed(notice(1, "ended")))
        assertEquals("Codex in Demo ended. 2 sessions have news.", text)
        pass(AgentNotices.ASK_MILLIS)
        answer(data = listed())
        assertEquals("Codex in Demo ended. 2 sessions have news.", text)
        banner.findViewById<Button>(R.id.agent_notice_close).performClick()
        assertFalse(shown)
        assertTrue(memory.pending.isEmpty())
    }

    @Test fun aRestartedHostForgetsTheEarlierNotices() = withScreen {
        announce(notice(kind = "waiting"))
        assertTrue(shown)
        pass(AgentNotices.ASK_MILLIS)
        answer(data = listed(notice(2, "waiting"), cursor = "bbbbbbbb:1"))
        assertEquals("Codex in Demo needs an approval.", text)
        assertEquals(setOf(2L), memory.pending.keys)
    }

    @Test fun tappingOpensTheSessionAndRemovesItsNotice() = withScreen {
        announce(notice(3), notice(7))
        banner.performClick()
        idle()
        assertEquals("Codex · Demo", shadowOf(dialog).title.toString())
        assertEquals(7L, menu.openSession)
        assertTrue(queue.take()!!.encode().decodeToString().contains("\"cursor\":\"7:0\""))
        assertEquals(setOf(3L), memory.pending.keys)
        assertEquals("Codex in Demo finished.", text)

        // The open session needs no notice, and closing it brings none back.
        pass(AgentNotices.ASK_MILLIS)
        answer(data = listed(notice(7)))
        assertEquals(setOf(3L), memory.pending.keys)
        dialog.dismiss()
        idle()
        assertNull(menu.openSession)
    }

    @Test fun tappingWithoutAConnectionOnlyExplains() = withScreen {
        announce(notice())
        notices.detach()
        menu.detach()
        assertTrue(shown)
        banner.performClick()
        idle()
        assertEquals("Connect to the PC to open this session.", ShadowToast.getTextOfLatestToast())
        assertTrue(shown)
        assertNull(queue.take())
    }

    @Test fun aRefusedProjectSwitchKeepsTheNotice() {
        val projects = object : ProjectSelector {
            override val current = "Demo"
            override fun select(name: String, done: (Boolean) -> Unit) = true
        }
        withScreen(projects = projects) {
            announce(notice(project = "Other"))
            banner.performClick()
            idle()
            assertEquals("This session is in Other. Switch to that project?", shadowOf(dialog).message.toString())
            dialog.getButton(AlertDialog.BUTTON_NEGATIVE).performClick()
            idle()
            assertTrue(shown)
            assertNull(queue.take())
        }
    }

    @Test fun pendingNoticesReturnWithANewScreen() {
        val memory = NoticeMemory()
        withScreen(memory) { announce(notice()) }
        withScreen(memory) {
            assertFalse(shown)
            notices.attach(background)
            assertFalse(shown)
            answer(data = listed())
            assertTrue(shown)
            assertEquals("Codex in Demo finished.", text)
        }
    }

    @Test fun disconnectingHidesTheBannerUntilTheNextAnswer() = withScreen {
        announce(notice())
        notices.release()
        assertFalse(shown)
        notices.attach(background)
        answer(status = "off")
        assertTrue(shown)
        assertEquals("Codex in Demo finished.", text)
    }

    @Test fun theMainScreenStartsWithoutABanner() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            assertEquals(View.GONE, controller.get().findViewById<View>(R.id.agent_notice).visibility)
        }
    }
}
