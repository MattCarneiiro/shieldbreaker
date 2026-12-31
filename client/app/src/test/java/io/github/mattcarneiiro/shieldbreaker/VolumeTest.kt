package io.github.mattcarneiiro.shieldbreaker

import android.os.Bundle
import android.os.Looper
import android.os.SystemClock
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.view.accessibility.AccessibilityNodeInfo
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

/** The volume bar against a queue that stands for the PC. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class VolumeTest {
    private val small = SmallRequests()
    private lateinit var activity: MainActivity

    private fun use(connected: Boolean = true, test: () -> Unit) =
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            activity = controller.get()
            idle()
            if (connected) {
                activity.remote.attach(RemoteActions())
                activity.volume.attach(small)
                idle()
            }
            test()
        }

    private fun idle(millis: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    private val piece get() = activity.findViewById<LevelView>(R.id.level)
    private val bar get() = piece.bar
    private val feedback get() = activity.findViewById<TextView>(R.id.action_result)
    private val known get() = bar.state as VolumeState.Known

    /** A request that waits for the PC, not yet answered. */
    private class Asked(val call: DevCall<*>, val sent: String) {
        fun value(name: String) = Regex("\"$name\":\"([^\"]*)\"").find(sent)?.groupValues?.get(1)
        val words get() = listOfNotNull(value("type"), value("level"), value("muted")).joinToString(" ")
    }

    private fun next(): Asked? = small.take()?.let { Asked(it, it.encode().decodeToString()) }

    private fun Asked.answer(status: String = "ok", level: Int = 40, muted: Boolean = false) {
        val data = if (status == "ok") ",\"data\":{\"level\":$level,\"muted\":$muted}" else ""
        requireNotNull(call.decode(("""{"version":1,"type":"${value("type")}_ack","requestId":"${value("requestId")}",""" +
            """"status":"$status"$data}""").toByteArray()))()
        idle()
    }

    private fun take() = requireNotNull(next())

    private fun connectAt(level: Int = 40, muted: Boolean = false) = take().answer(level = level, muted = muted)

    private fun x(percent: Int): Float {
        val dp = activity.resources.displayMetrics.density
        return 16 * dp + (bar.width - 90 * dp) * percent / 100f
    }

    private fun touch(action: Int, percent: Int, down: Float = bar.height / 2f) {
        val now = SystemClock.uptimeMillis()
        val event = MotionEvent.obtain(now, now, action, x(percent), down, 0)
        bar.dispatchTouchEvent(event)
        event.recycle()
        idle()
    }

    private fun drag(from: Int, vararg to: Int) {
        touch(MotionEvent.ACTION_DOWN, from)
        to.forEach { touch(MotionEvent.ACTION_MOVE, it) }
    }

    @Test fun readsOnConnectingAndShowsTheValueOnBothScreens() = use {
        assertEquals(VolumeState.Waiting, bar.state)
        val first = take()
        assertEquals("audio_state", first.words)
        first.answer(level = 63, muted = true)

        assertEquals(VolumeState.Known(63, true), bar.state)
        assertEquals("PC volume, 63 percent, muted", bar.contentDescription)
        assertEquals(VolumeState.Known(63, true), activity.findViewById<LevelView>(R.id.control_level).bar.state)
        assertEquals("Unmute the PC", piece.mute.contentDescription)
    }

    @Test fun offlineItSaysSoAndSendsNothing() = use(connected = false) {
        assertEquals(VolumeState.Offline, bar.state)
        assertFalse(piece.mute.isEnabled)
        touch(MotionEvent.ACTION_DOWN, 50)
        touch(MotionEvent.ACTION_UP, 50)
        assertTrue(feedback.text.toString(), feedback.text.startsWith("Not connected"))
        assertNull(next())
    }

    @Test fun followsTheFingerAtOnceAndSendsOnlyTheNewestLevel() = use {
        connectAt(40)
        drag(40, 55, 70, 80)

        assertEquals(80, known.level)
        val sent = take()
        assertEquals("audio_set 80", sent.words)
        assertNull("Older levels were replaced while they waited", next())
        sent.answer(level = 80)
        touch(MotionEvent.ACTION_UP, 80)
        assertEquals(80, known.level)
        assertNull("Letting go where it was sends nothing more", next())
    }

    @Test fun aSlowAnswerNeverMovesTheBarBack() = use {
        connectAt(40)
        drag(40, 60)
        val old = take()
        assertEquals("audio_set 60", old.words)
        touch(MotionEvent.ACTION_MOVE, 90)

        old.answer(level = 60)
        assertEquals(90, known.level)
        touch(MotionEvent.ACTION_UP, 90)
        old.answer(level = 60)
        assertEquals(90, known.level)

        take().answer(level = 89)
        assertEquals("The PC has the last word once nothing newer waits", 89, known.level)
    }

    @Test fun aReadingThatWaitedBeforeAChangeIsNotTaken() = use {
        connectAt(40)
        activity.volume.changedOnPc()
        idle(300)
        val reading = take()
        assertEquals("audio_state", reading.words)
        drag(40, 75)
        touch(MotionEvent.ACTION_UP, 75)

        reading.answer(level = 40)
        assertEquals(75, known.level)
        take().answer(level = 75)
        assertEquals(75, known.level)
    }

    @Test fun aTapSetsTheValueAndAVerticalSwipeDoesNot() = use {
        connectAt(40)
        touch(MotionEvent.ACTION_DOWN, 25)
        touch(MotionEvent.ACTION_UP, 25)
        assertEquals(25, known.level)
        assertEquals("audio_set 25", take().words)

        touch(MotionEvent.ACTION_DOWN, 25)
        touch(MotionEvent.ACTION_MOVE, 26, down = bar.height / 2f + 200)
        touch(MotionEvent.ACTION_CANCEL, 26)
        assertEquals(25, known.level)
        assertNull(next())
    }

    @Test fun theMuteKeyChangesOnlyTheMute() = use {
        connectAt(40)
        piece.mute.performClick()
        idle()
        assertEquals(VolumeState.Known(40, true), bar.state)
        val sent = take()
        assertEquals("audio_set true", sent.words)
        // The answer to the mute must not move the level.
        sent.answer(level = 12, muted = true)
        assertEquals(VolumeState.Known(40, true), bar.state)

        piece.mute.performClick()
        idle()
        assertEquals("audio_set false", take().words)
    }

    @Test fun keysAndAScreenReaderCanSetTheLevel() = use {
        connectAt(40)
        bar.onKeyDown(KeyEvent.KEYCODE_DPAD_RIGHT, KeyEvent(KeyEvent.ACTION_DOWN, KeyEvent.KEYCODE_DPAD_RIGHT))
        assertEquals(45, known.level)
        assertTrue(bar.performAccessibilityAction(AccessibilityNodeInfo.ACTION_SCROLL_BACKWARD, null))
        assertEquals(40, known.level)
        assertTrue(bar.performAccessibilityAction(AccessibilityNodeInfo.AccessibilityAction.ACTION_SET_PROGRESS.id,
            Bundle().apply { putFloat(AccessibilityNodeInfo.ACTION_ARGUMENT_PROGRESS_VALUE, 130f) }))
        assertEquals(100, known.level)
        assertEquals("audio_set 100", take().words)

        val node = bar.createAccessibilityNodeInfo()
        assertEquals("android.widget.SeekBar", node.className)
        assertEquals(100f, node.rangeInfo.current)
    }

    @Test fun aRefusalPutsALockOnThePieceAndTheBarExplains() = use {
        take().answer("blocked")
        assertEquals(VolumeState.Blocked, bar.state)
        assertTrue(piece.mute.blocked)
        assertEquals("Nothing was asked by the user yet", View.GONE, feedback.visibility)
        idle(30_000)
        assertNull("A locked piece does not ask by the clock", next())

        touch(MotionEvent.ACTION_DOWN, 50)
        touch(MotionEvent.ACTION_UP, 50)
        take().answer("blocked")
        assertTrue(feedback.text.toString(), "Allow media.level" in feedback.text)

        piece.mute.performClick()
        idle()
        take().answer(level = 33)
        assertEquals("The lock goes when the PC accepts", VolumeState.Known(33, false), bar.state)
        assertFalse(piece.mute.blocked)
    }

    @Test fun aPcWithoutASoundOutputSaysSo() = use {
        take().answer("unavailable")
        assertEquals(VolumeState.Unavailable, bar.state)
        assertEquals("No sound output on the PC", bar.contentDescription)
    }

    @Test fun asksEveryFiveSecondsOnlyWhileItIsOnTheScreen() = use {
        connectAt()
        idle(5_000)
        take().answer(level = 51)
        assertEquals(51, known.level)

        activity.tap(R.id.place_projects)
        idle(20_000)
        assertNull(next())

        activity.tap(R.id.place_control)
        assertEquals("Opening a screen reads at once", "audio_state", take().words)
        idle(5_000)
        assertEquals("audio_state", take().words)
    }

    @Test fun aVolumeKeyReadsTheValueAgain() = use {
        connectAt()
        val actions = RemoteActions()
        activity.remote.attach(actions)
        activity.findViewById<ControllerView>(R.id.controller).keys
            .first { it.second == RemoteAction.MEDIA_VOLUME_UP }.first.performClick()
        activity.remote.complete(requireNotNull(
            actions.processNext(0) { ProbeReply(feedback = ActionFeedback(ActionStatus.EXECUTED)) }))
        idle(300)
        assertEquals("audio_state", take().words)
    }

    @Test fun losingTheConnectionEndsTheValue() = use {
        connectAt()
        drag(40, 60)
        val late = take()
        activity.volume.detach()
        assertEquals(VolumeState.Offline, bar.state)
        late.answer(level = 60)
        assertEquals(VolumeState.Offline, bar.state)
        idle(20_000)
        assertNull(next())
    }

    @Test fun theRequestsMatchTheContract() {
        fun fixture(name: String) = requireNotNull(javaClass.getResource("/$name.json")).readText()
        fun compact(text: String) = text.filterNot(Char::isWhitespace)
        val state = UUID.fromString("8c1f5a2e-6d94-4b17-a3c8-0e7b92d4f615")
        val set = UUID.fromString("d4a09b73-2e58-4c6f-b1a4-97f3c8065e2d")

        val read = AudioRequest.state(state)
        assertEquals(compact(fixture("audio_state")), read.encode().decodeToString())
        assertEquals(DevOutcome.Reply(AudioReply.Volume(42, false)), read.decode(fixture("audio_state_ack").toByteArray()))
        val level = AudioRequest.level(42, set)
        assertEquals(compact(fixture("audio_set")), level.encode().decodeToString())
        assertEquals(DevOutcome.Reply(AudioReply.Volume(42, false)), level.decode(fixture("audio_set_ack").toByteArray()))

        fun decode(tail: String) = AudioRequest.state(state).decode(
            """{"version":1,"type":"audio_state_ack","requestId":"$state",$tail}""".toByteArray())
        assertEquals(DevOutcome.Blocked, decode("\"status\":\"blocked\""))
        assertEquals(DevOutcome.Reply(AudioReply.Unavailable), decode("\"status\":\"unavailable\""))
        for (wrong in listOf(
            "\"status\":\"ok\"",
            "\"status\":\"failed\"",
            "\"status\":\"unavailable\",\"data\":{\"level\":1,\"muted\":false}",
            "\"status\":\"ok\",\"data\":{\"level\":101,\"muted\":false}",
            "\"status\":\"ok\",\"data\":{\"level\":-1,\"muted\":false}",
            "\"status\":\"ok\",\"data\":{\"level\":\"1\",\"muted\":false}",
            "\"status\":\"ok\",\"data\":{\"level\":1,\"muted\":\"false\"}",
            "\"status\":\"ok\",\"data\":{\"level\":1}",
            "\"status\":\"ok\",\"data\":{\"level\":1,\"muted\":false,\"device\":\"x\"}"
        )) assertNull(wrong, decode(wrong))
        assertThrows(IllegalArgumentException::class.java) { AudioRequest.level(101) }
    }
}
