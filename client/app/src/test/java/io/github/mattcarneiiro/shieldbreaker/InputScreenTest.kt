package io.github.mattcarneiiro.shieldbreaker

import android.os.Looper
import android.os.SystemClock
import android.view.MotionEvent
import android.view.View
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.TextView
import java.time.Duration
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35], qualifiers = "w600dp-h960dp-port-xhdpi")
class InputScreenTest {
    private val queue = InputQueue()
    private lateinit var activity: MainActivity

    private fun use(connected: Boolean = true, test: () -> Unit) =
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            activity = controller.get()
            if (connected) {
                activity.remote.attach(RemoteActions())
                activity.input.attach(queue)
            }
            activity.tap(R.id.open_input)
            test()
        }

    private fun idle(millis: Long = 0) = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(millis))

    /** What the PC gets next, as words. It answers with the status. */
    private fun answer(status: String = "done"): String? {
        val call = queue.take() ?: return null
        val sent = call.encode().decodeToString()
        fun value(name: String) = Regex("\"$name\":\"([^\"]*)\"").find(sent)?.groupValues?.get(1)
        requireNotNull(call.decode(("""{"version":1,"type":"${value("type")}_ack","requestId":"${value("requestId")}",""" +
            """"status":"$status"}""").toByteArray()))()
        idle()
        return listOf("action", "x", "y", "key", "text").mapNotNull(::value).joinToString(" ")
    }

    private fun answers() = generateSequence { answer() }.toList()
    private val surface get() = activity.findViewById<TouchSurface>(R.id.input_surface)
    private val field get() = activity.findViewById<EditText>(R.id.input_text)
    private val send get() = activity.findViewById<ShardButton>(R.id.input_send)
    private val bar get() = activity.findViewById<TextView>(R.id.action_result)

    private fun touch(view: View, action: Int, vararg at: Pair<Float, Float>, start: Long = SystemClock.uptimeMillis(), wait: Long = 0) {
        val properties = Array(at.size) { MotionEvent.PointerProperties().apply { id = it } }
        val coordinates = Array(at.size) { MotionEvent.PointerCoords().apply { x = at[it].first; y = at[it].second } }
        val event = MotionEvent.obtain(start, start + wait, action, at.size, properties, coordinates, 0, 0, 1f, 1f, 0, 0, 0, 0)
        view.dispatchTouchEvent(event)
        event.recycle()
        idle()
    }

    private val secondDown = MotionEvent.ACTION_POINTER_DOWN or (1 shl MotionEvent.ACTION_POINTER_INDEX_SHIFT)
    private val secondUp = MotionEvent.ACTION_POINTER_UP or (1 shl MotionEvent.ACTION_POINTER_INDEX_SHIFT)

    @Test fun opensFromHomeAndControlAndGoesBackThere() = use {
        assertEquals("Mouse & keys", activity.findViewById<TextView>(R.id.deck_title).text)
        activity.tap(R.id.back_to_deck)
        assertEquals(View.VISIBLE, activity.findViewById<View>(R.id.deck).visibility)
        activity.tap(R.id.place_control)
        activity.tap(R.id.control_input)
        assertEquals(View.VISIBLE, activity.findViewById<View>(R.id.input_screen).visibility)
        activity.tap(R.id.back_to_deck)
        assertEquals(View.VISIBLE, activity.findViewById<View>(R.id.control_screen).visibility)
    }

    @Test fun oneFingerMovesAndATapClicks() = use {
        assertEquals("The permission is asked at once", "move 0 0", answer())
        touch(surface, MotionEvent.ACTION_DOWN, 100f to 100f)
        touch(surface, MotionEvent.ACTION_MOVE, 200f to 50f)
        touch(surface, MotionEvent.ACTION_MOVE, 300f to 0f)
        touch(surface, MotionEvent.ACTION_UP, 300f to 0f)
        val (action, x, y) = answers().single().split(' ')
        assertEquals("move", action)
        assertTrue(x, x.toInt() in 200..260)
        assertTrue(y, y.toInt() in -130..-100)

        touch(surface, MotionEvent.ACTION_DOWN, 100f to 100f)
        touch(surface, MotionEvent.ACTION_MOVE, 102f to 101f)
        touch(surface, MotionEvent.ACTION_UP, 102f to 101f)
        assertEquals(listOf("click 0 0"), answers())

        // A finger that rests is not a click.
        touch(surface, MotionEvent.ACTION_DOWN, 100f to 100f)
        touch(surface, MotionEvent.ACTION_UP, 100f to 100f, wait = 900)
        assertEquals(emptyList<String>(), answers())
        surface.performClick()
        assertEquals(listOf("click 0 0"), answers())
    }

    @Test fun twoFingersScrollOrClickRight() = use {
        answers()
        touch(surface, MotionEvent.ACTION_DOWN, 100f to 100f)
        touch(surface, secondDown, 100f to 100f, 200f to 100f)
        touch(surface, secondUp, 100f to 100f, 200f to 100f)
        touch(surface, MotionEvent.ACTION_UP, 100f to 100f)
        assertEquals(listOf("rightclick 0 0"), answers())

        touch(surface, MotionEvent.ACTION_DOWN, 100f to 100f)
        touch(surface, secondDown, 100f to 100f, 200f to 100f)
        touch(surface, MotionEvent.ACTION_MOVE, 100f to 200f, 200f to 200f)
        // The middle of the fingers jumps when one leaves. The pointer must not.
        touch(surface, secondUp, 100f to 200f, 200f to 200f)
        touch(surface, MotionEvent.ACTION_UP, 100f to 200f)
        val sent = answers().single().split(' ')
        assertEquals(listOf("scroll", "0"), sent.take(2))
        assertTrue(sent[2].toInt() in 100..170)
    }

    @Test fun theLeftButtonStaysDownWithTheFinger() = use {
        answers()
        val left = activity.findViewById<View>(R.id.input_left)
        touch(left, MotionEvent.ACTION_DOWN, 60f to 40f)
        assertEquals(listOf("down 0 0"), answers())
        idle(1100)
        assertEquals("The PC hears that the finger is there", listOf("move 0 0"), answers())
        touch(left, MotionEvent.ACTION_UP, 60f to 40f)
        assertEquals(listOf("up 0 0"), answers())
        idle(1100)
        assertEquals(emptyList<String>(), answers())

        left.performClick()
        assertEquals(listOf("down 0 0", "up 0 0"), answers())
        activity.findViewById<View>(R.id.input_right).performClick()
        assertEquals(listOf("rightclick 0 0"), answers())

        touch(left, MotionEvent.ACTION_DOWN, 60f to 40f)
        activity.tap(R.id.back_to_deck)
        assertEquals("Leaving lets it go", listOf("down 0 0", "up 0 0"), answers())

        activity.tap(R.id.open_input)
        answers()
        touch(left, MotionEvent.ACTION_DOWN, 60f to 40f)
        assertEquals("down 0 0", answer("blocked"))
        idle(1100)
        assertEquals("A refused button asks nothing more", emptyList<String>(), answers())
    }

    @Test fun sendsATextInPartsAndEmptiesTheField() = use {
        answers()
        field.setText("a".repeat(200) + "bc")
        send.performClick()
        send.performClick()
        assertFalse(field.isEnabled)
        assertEquals(listOf("a".repeat(200), "bc"), answers())
        assertEquals("", field.text.toString())
        assertTrue(field.isEnabled && send.isEnabled)

        field.setText("x")
        field.onEditorAction(EditorInfo.IME_ACTION_SEND)
        assertEquals(listOf("x"), answers())
        send.performClick()
        assertEquals(emptyList<String>(), answers())
    }

    @Test fun keepsTheTextThatThePcDidNotType() = use {
        answers()
        field.setText("a".repeat(200) + "bc")
        send.performClick()
        answer()
        answer("failed")
        assertEquals("bc", field.text.toString())
        assertTrue(bar.text.contains("Unlock the PC"))

        send.performClick()
        activity.input.detach()
        assertEquals("bc", field.text.toString())
        assertTrue(bar.text.contains("Check on the PC"))
    }

    @Test fun everyKeyIsThere() = use {
        answers()
        for (key in PcKey.entries) {
            activity.findViewById<View>(R.id.input_screen).findViewWithTag<View>(key).performClick()
            assertEquals(listOf(key.wire), answers())
        }
    }

    @Test fun aMissingPermissionShowsALockUntilThePcAccepts() = use {
        answer("blocked")
        assertTrue(surface.locked)
        assertTrue(bar.text.toString(), bar.text.contains("Allow the mouse in ShieldBreaker on the PC."))
        touch(surface, MotionEvent.ACTION_DOWN, 100f to 100f)
        touch(surface, MotionEvent.ACTION_MOVE, 200f to 100f)
        answer("blocked")
        // The rest of this touch asks nothing.
        touch(surface, MotionEvent.ACTION_MOVE, 300f to 100f)
        assertEquals(emptyList<String>(), answers())
        touch(surface, MotionEvent.ACTION_UP, 300f to 100f)
        surface.onBegin()
        surface.performClick()
        assertEquals(listOf("click 0 0"), answers())
        assertFalse(surface.locked)
        assertEquals("The old refusal is gone", View.GONE, bar.visibility)

        val enter = activity.findViewById<View>(R.id.input_screen).findViewWithTag<ShardButton>(PcKey.ENTER)
        enter.performClick()
        answer("blocked")
        assertTrue(enter.blocked && send.blocked)
        assertTrue(bar.text.contains("Allow the keyboard"))
        enter.performClick()
        answer()
        assertFalse(enter.blocked)
        surface.performClick()
        answer("protected")
        assertTrue(bar.text.contains("ShieldBreaker is in the way"))
    }

    @Test fun withoutAConnectionItSaysSo() = use(connected = false) {
        assertFalse(send.isEnabled)
        assertTrue(field.isEnabled)
        touch(surface, MotionEvent.ACTION_DOWN, 100f to 100f)
        touch(surface, MotionEvent.ACTION_UP, 100f to 100f)
        assertTrue(bar.text.contains("Not connected"))
        assertTrue(queue.isEmpty)
    }
}
