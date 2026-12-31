package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.view.View
import android.widget.TextView
import java.time.Duration
import java.util.UUID
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class PermissionAskTest {
    private val small = SmallRequests()
    private val actions = RemoteActions()
    private val input = InputQueue()
    private lateinit var activity: MainActivity

    private fun use(test: () -> Unit) = Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
        activity = controller.get()
        activity.remote.attach(actions)
        activity.input.attach(input)
        activity.parts.forEach { it.attach(small) }
        idle()
        test()
    }

    private fun idle(millis: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    private val bar get() = activity.findViewById<TextView>(R.id.action_result)
    private val offer get() = activity.findViewById<ShardButton>(R.id.action_offer)
    private val title get() = bar.text.toString().substringBefore('\n')

    private fun DevCall<*>.sent() = encode().decodeToString()

    private fun value(sent: String, name: String) = Regex("\"$name\":\"([^\"]*)\"").find(sent)?.groupValues?.get(1)

    private fun reply(call: DevCall<*>, status: String) {
        val sent = call.sent()
        requireNotNull(call.decode(("""{"version":1,"type":"${value(sent, "type")}_ack",""" +
            """"requestId":"${value(sent, "requestId")}","status":"$status"}""").toByteArray()))()
        idle()
    }

    /** What the waiting question of the tablet asks for. The PC answers with the status. */
    private fun answer(status: String): String? {
        val call = small.take("grant_ask") ?: return null
        val sent = call.sent()
        assertEquals("grant_ask", value(sent, "type"))
        reply(call, status)
        return value(sent, "for")
    }

    /** A tap on a tile of the first page, which the PC refuses. */
    private fun refusedTap(): ShardButton {
        activity.remote.update(emptySet())
        val tile = activity.tiles.findViewWithTag<ShardButton>("button_0")
        tile.performClick()
        activity.remote.complete(requireNotNull(actions.processNext(0) {
            ProbeReply(feedback = ActionFeedback(ActionStatus.DENIED))
        }))
        idle()
        return tile
    }

    private fun tapOffer() {
        assertEquals(View.VISIBLE, offer.visibility)
        offer.performClick()
        idle()
    }

    /** The same place cancels, after a moment. */
    private fun cancel() {
        idle(700)
        assertEquals("Cancel", offer.text.toString())
        tapOffer()
    }

    private fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()

    private fun compact(name: String) = fixture(name).replace(Regex("\\s*\\n\\s*"), "").replace("\": ", "\":")

    @Test fun theRequestFollowsTheContract() {
        val id = UUID.fromString("2f0c6a5e-9b1d-4c83-8a47-d5e91b3f7a60")
        fun request() = GrantAskRequest("input.mouse", id)
        assertEquals(compact("grant_ask"), request().encode().decodeToString())
        val ack = fixture("grant_ask_ack")
        assertEquals(DevOutcome.Reply(GrantAnswer.WAITING), request().decode(ack.toByteArray()))
        for (answer in GrantAnswer.entries) assertEquals(DevOutcome.Reply(answer),
            request().decode(ack.replace("waiting", answer.wire).toByteArray()))
        assertNull(request().decode(ack.replace("waiting", "yes").toByteArray()))
        assertNull(request().decode(ack.replace("\"status\"", "\"data\": {}, \"status\"").toByteArray()))
        for (what in listOf("", "a b", "Input.mouse", "input.mouse\n", "*")) {
            assertThrows(IllegalArgumentException::class.java) { GrantAskRequest(what) }
        }
    }

    private fun next(type: String) = requireNotNull(small.take(type)) { "The PC is not asked for $type" }

    @Test fun whatIsBlockedOnAnyScreenOffersToAskAndReadsAfterAYes() = use {
        activity.tap(R.id.place_control)
        reply(next("audio_state"), "blocked")
        val level = activity.findViewById<LevelView>(R.id.control_level)
        level.mute.performClick()
        reply(next("audio_state"), "blocked")
        assertEquals("Blocked · Volume", title)
        tapOffer()
        assertEquals("media.level", answer("allowed"))
        next("audio_state")

        activity.tap(R.id.place_home)
        activity.tap(R.id.place_control)
        reply(next("pc_status"), "blocked")
        cluster(activity.findViewById(R.id.control_groups))!!.performClick()
        idle()
        assertEquals("Blocked on the PC", title)
        tapOffer()
        assertEquals("pc.status", answer("allowed"))
        next("pc_status")

        activity.tap(R.id.control_programs)
        reply(next("programs_list"), "blocked")
        val ask = activity.findViewById<ShardButton>(R.id.programs_action)
        assertEquals("Ask the PC", ask.text.toString())
        assertNotEquals("The screen says it already", View.VISIBLE, bar.visibility)
        ask.performClick()
        idle()
        assertEquals("app.open", answer("allowed"))
        next("programs_list")
        assertFalse(activity.findViewById<ShardButton>(R.id.control_programs).blocked)
    }

    @Test fun aBlockedSleepOffersToAskAndNeverSleeps() = use {
        activity.remote.update(emptySet())
        activity.tap(R.id.place_control)
        activity.findViewById<View>(R.id.control_groups).findViewWithTag<View>(RemoteAction.PC_SLEEP).performClick()
        idle()
        tapOffer()
        assertEquals("pc.sleep", answer("allowed"))
        assertNull(actions.processNext(0) { error("Slept") })
    }

    @Test fun aRefusedTapOffersToAskAndAYesOnlyTakesTheLockAway() = use {
        val tile = refusedTap()
        assertEquals("Ask the PC", offer.text.toString())
        assertEquals("Ask the PC to allow: ${activity.getString(RemoteAction.OPEN_NOTEPAD.feedbackLabel)}",
            offer.spoken())
        assertTrue(offer.height >= offer.dp(48))
        assertNull("Nothing is asked without a tap", small.take("grant_ask"))

        tapOffer()
        assertEquals("Answer on the PC", title)
        assertEquals("Cancel the question to the PC", offer.spoken())
        assertEquals("app.notepad", answer("waiting"))
        assertNull(small.take("grant_ask"))
        idle(1000)
        assertEquals("app.notepad", answer("waiting"))
        assertTrue(tile.blocked)

        idle(1000)
        assertEquals("app.notepad", answer("allowed"))
        assertEquals("Allowed on the PC", title)
        assertEquals(View.GONE, offer.visibility)
        assertFalse(tile.blocked)
        assertNull("The refused tap is not sent again", actions.processNext(0) { error("Sent again") })
        idle(5000)
        assertEquals(View.GONE, bar.visibility)
        assertNull(small.take("grant_ask"))
    }

    @Test fun everyOtherEndIsSaidAndAsksNoMore() = use {
        for ((status, said) in listOf("declined" to "The PC didn't allow it", "busy" to "The PC has another question open",
            "unknown" to "Can't ask the PC now", "unavailable" to "Can't ask the PC now", "blocked" to "Can't ask the PC now")) {
            activity.permissions.ask("docker_list", "Docker")
            answer(status)
            assertEquals(status, said, title)
            assertEquals(View.GONE, offer.visibility)
            idle(3000)
            assertNull(small.take("grant_ask"))
        }
    }

    @Test fun cancelStopsAskingAndADoubleTapDoesNotCancel() = use {
        refusedTap()
        tapOffer()
        // The second tap of a double tap.
        tapOffer()
        assertEquals("Answer on the PC", title)
        val late = requireNotNull(small.take("grant_ask"))
        cancel()
        assertEquals(View.GONE, bar.visibility)
        reply(late, "allowed")
        assertEquals(View.GONE, bar.visibility)
        // A request that waited for the connection before the cancel may still go. Nothing new follows it.
        small.take("grant_ask")
        idle(3000)
        assertNull(small.take("grant_ask"))

        // The PC still holds the question that was left, so another one waits for it.
        activity.permissions.ask("input.keyboard", "Keyboard")
        answer("busy")
        assertEquals("Answer on the PC", title)
        idle(1000)
        answer("waiting")
        assertEquals("Answer on the PC", title)
    }

    @Test fun theQuestionStaysOnTheBarThroughOtherMessages() = use {
        activity.permissions.ask("docker_list", "Docker")
        bar.performClick()
        assertEquals("Answer on the PC", title)
        activity.remote.note("Something else", R.string.add_hint)
        assertEquals("Something else", title)
        assertEquals(View.GONE, offer.visibility)
        idle(3000)
        assertEquals("Answer on the PC", title)
        activity.tap(R.id.place_control)
        assertEquals("Answer on the PC", title)
        assertEquals(View.VISIBLE, offer.visibility)
    }

    @Test fun aLostConnectionEndsTheQuestion() = use {
        activity.permissions.ask("docker_list", "Docker")
        requireNotNull(small.take("grant_ask"))
        activity.remote.detach()
        activity.parts.forEach { it.detach() }
        idle(3000)
        assertNull(small.take("grant_ask"))
        assertEquals(View.GONE, bar.visibility)
        activity.permissions.ask("docker_list", "Docker")
        assertEquals("Not connected to the PC", title)
        assertNull(small.take("grant_ask"))
    }

    @Test fun mouseAndKeysAsksAndUnlocksAtOnce() = use {
        fun pc(status: String) = reply(requireNotNull(input.take()), status)
        val surface = { activity.findViewById<TouchSurface>(R.id.input_surface) }
        activity.tap(R.id.open_input)
        pc("blocked")
        assertTrue(surface().locked)
        assertEquals("Blocked on the PC", title)
        tapOffer()
        assertEquals("input.mouse", answer("waiting"))

        // Another touch while the PC decides doesn't take the question off the bar.
        val rightKey = activity.findViewById<View>(R.id.input_right)
        rightKey.performClick()
        pc("blocked")
        assertEquals("Answer on the PC", title)
        // The mouse is granted already, but the PC takes no input while a question is open.
        rightKey.performClick()
        pc("protected")
        assertEquals("Answer on the PC", title)

        idle(1000)
        answer("allowed")
        assertEquals("Allowed on the PC", title)
        assertFalse(surface().locked)
        assertNull("The refused click is not sent again", input.take())
    }

    @Test fun aBlockedToolOffersToAskInItsDialog() = use {
        class Containers : DevRequest<String>("docker_list") {
            override fun read(status: String, data: Map<String, Any?>?) = status
        }
        val queue = DevQueue()
        activity.devMenu.attach(queue)
        activity.devMenu.submit(Containers()) { fail("It was blocked") }
        reply(requireNotNull(queue.take()), "blocked")
        val dialog = ShadowAlertDialog.getLatestAlertDialog()
        assertEquals("Ask the PC", dialog.getButton(AlertDialog.BUTTON_NEUTRAL).text.toString())
        dialog.getButton(AlertDialog.BUTTON_NEUTRAL).performClick()
        idle()
        assertFalse(dialog.isShowing)
        assertEquals("Answer on the PC", title)
        assertTrue(bar.text.toString(), bar.text.endsWith("Docker containers"))
        assertEquals("docker_list", answer("waiting"))
    }
}
