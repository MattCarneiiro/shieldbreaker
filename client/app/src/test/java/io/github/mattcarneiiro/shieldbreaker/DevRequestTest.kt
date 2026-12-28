package io.github.mattcarneiiro.shieldbreaker

import android.os.Looper
import android.widget.Button
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import java.util.UUID

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class DevRequestTest {
    private val id = UUID.fromString("2bf9f0aa-6f3e-4d1c-9a55-0c6a8b0a4a11")

    private inner class Echo : DevRequest<String>("echo", mapOf("text" to "hi"), id = id) {
        override fun read(status: String, data: Map<String, Any?>?): String? =
            if (status == "ok" && data?.keys == setOf("text")) data["text"] as? String else null
    }

    private fun ack(tail: String) = """{"version":1,"type":"echo_ack","requestId":"$id",$tail}""".toByteArray()

    @Test fun encodesFlatArgumentsAndDecodesTheEnvelope() {
        assertEquals("""{"version":1,"type":"echo","requestId":"$id","text":"hi"}""", Echo().encode().decodeToString())
        assertEquals(DevOutcome.Reply("yes"), Echo().decode(ack(""""status":"ok","data":{"text":"yes"}""")))
        assertEquals(DevOutcome.Blocked, Echo().decode(ack(""""status":"blocked"""")))
    }

    @Test fun rejectsRepliesOutsideTheContract() {
        for (tail in listOf(
            """"status":"ok"""", """"status":"other","data":{"text":"yes"}""", """"status":"ok","data":{"text":1}""",
            """"status":"ok","data":{"text":"a","text":"b"}""", """"status":"ok","data":[]""",
            """"status":"ok","data":{"text":"yes"},"more":1""", """"status":"blocked","data":{}""",
            """"status":"ok","data":{"text":1.5}"""
        )) assertNull(tail, Echo().decode(ack(tail)))
        assertNull(Echo().decode(ack(""""status":"ok","data":{"text":"yes"}""") + " x".toByteArray()))
        assertNull(Echo().decode(ack(""""status":"ok","data":{"text":"${"x".repeat(1024)}"}""")))
        assertNull(DevReplyId(UUID.randomUUID()).decode(ack(""""status":"blocked"""")))
    }

    private class DevReplyId(id: UUID) : DevRequest<String>("echo", id = id) {
        override fun read(status: String, data: Map<String, Any?>?) = status
    }

    @Test fun menuSendsOneRequestExplainsBlocksAndClosesOnDisconnect() {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val button = controller.get().findViewById<Button>(R.id.dev_menu)
            val replies = mutableListOf<String>()
            val menu = DevMenu(button, listOf(object : DevTool {
                override val label = R.string.projects
                override fun open(menu: DevMenu) { menu.submit(Echo(), replies::add) }
            }))
            assertFalse(button.isEnabled)
            val queue = DevQueue()
            menu.attach(queue)
            button.performClick()
            shadowOf(ShadowAlertDialog.getLatestAlertDialog()).clickOnItem(0)
            shadowOf(Looper.getMainLooper()).idle()
            assertFalse(button.isEnabled)
            assertFalse(menu.submit(Echo(), replies::add))
            queue.take()!!.decode(ack(""""status":"ok","data":{"text":"yes"}"""))!!()
            assertEquals(listOf("yes"), replies)
            assertTrue(button.isEnabled)

            assertTrue(menu.submit(Echo(), replies::add))
            queue.take()!!.decode(ack(""""status":"blocked""""))!!()
            val blocked = ShadowAlertDialog.getLatestAlertDialog()
            assertTrue(blocked.isShowing)

            assertTrue(menu.submit(Echo(), replies::add))
            val late = queue.take()!!.decode(ack(""""status":"ok","data":{"text":"late"}"""))!!
            menu.detach()
            assertFalse(blocked.isShowing)
            late()
            assertEquals(listOf("yes"), replies)
            assertFalse(button.isEnabled)
        }
    }
}
