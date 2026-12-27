package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.widget.Button
import android.widget.TextView
import com.google.gson.JsonParser
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class WslToolTest {
    private val queue = DevQueue()

    /** Answers the queued request with its own request ID and returns what was sent. */
    private fun answer(tail: String): Map<String, String> {
        val call = requireNotNull(queue.take()) { "No request was sent" }
        val sent = JsonParser.parseString(call.encode().decodeToString()).asJsonObject
        val body = """{"version":1,"type":"${sent["type"].asString}_ack","requestId":"${sent["requestId"].asString}",$tail}"""
        requireNotNull(call.decode(body.toByteArray())) { "Reply refused: $body" }()
        idle()
        return sent.entrySet().filter { it.key in setOf("type", "distribution") }.associate { it.key to it.value.asString }
    }

    private fun listed(truncated: Boolean = false, vararg names: String) = answer(""""status":"ok","data":{"distributions":[${
        names.mapIndexed { index, name ->
            """{"name":"$name","version":${2 - index % 2},"running":${index == 0},"default":${index == 0}}"""
        }.joinToString(",")
    }],"truncated":$truncated}""")

    private fun idle() = shadowOf(Looper.getMainLooper()).idle()
    private fun dialog() = ShadowAlertDialog.getLatestAlertDialog() as AlertDialog
    private fun title() = shadowOf(dialog()).title.toString()
    private fun message() = dialog().findViewById<TextView>(android.R.id.message).text.toString()
    private fun press(button: Int) {
        dialog().getButton(button).performClick()
        idle()
    }

    private fun run(test: (DevMenu) -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { controller ->
            val menu = DevMenu(controller.get().findViewById<Button>(R.id.dev_menu), DevMenu.TOOLS)
            menu.attach(queue)
            test(menu)
        }
    }

    @Test fun theDeveloperMenuListsDistributionsWithTheirState() = run { menu ->
        assertTrue(WslTool in DevMenu.TOOLS)
        WslTool.open(menu)
        assertEquals(mapOf("type" to "wsl_list"), listed(false, "Ubuntu", "Debian"))
        assertEquals("WSL", title())
        val items = dialog().listView.adapter
        assertEquals(2, items.count)
        assertEquals("Ubuntu\nRunning · WSL 2 · Default", items.getItem(0).toString())
        assertEquals("Debian\nStopped · WSL 1", items.getItem(1).toString())

        press(AlertDialog.BUTTON_NEUTRAL)
        assertEquals(mapOf("type" to "wsl_list"), listed(true, "Ubuntu"))
        assertEquals("WSL · partial list", title())
    }

    @Test fun opensATerminalOnlyAfterConfirmation() = run { menu ->
        WslTool.open(menu)
        listed(false, "Ubuntu", "Debian")
        shadowOf(dialog()).clickOnItem(1)
        idle()
        assertEquals("Open Debian?", title())
        assertNull(queue.take())
        press(AlertDialog.BUTTON_NEGATIVE)
        assertNull(queue.take())

        WslTool.open(menu)
        listed(false, "Ubuntu")
        shadowOf(dialog()).clickOnItem(0)
        idle()
        press(AlertDialog.BUTTON_POSITIVE)
        assertEquals(mapOf("type" to "wsl_open", "distribution" to "Ubuntu"),
            answer(""""status":"opened","data":{"distribution":"Ubuntu","project":"ShieldBreaker"}"""))
        assertEquals("Opening a terminal for Ubuntu on the PC, in project ShieldBreaker.", message())
    }

    @Test fun explainsEveryOpenResult() = run { menu ->
        for ((tail, text) in listOf(
            """"status":"opened","data":{"distribution":"Ubuntu","project":null}""" to
                "Opening a terminal for Ubuntu on the PC, in its home folder.",
            """"status":"not_found"""" to "That distribution is no longer available on the PC.",
            """"status":"wsl_unavailable"""" to "WSL is unavailable on the Windows Host.",
            """"status":"failed"""" to "The Windows Host could not open the terminal.",
            """"status":"blocked"""" to menu.context.getString(R.string.dev_blocked)
        )) {
            WslTool.open(menu)
            listed(false, "Ubuntu")
            shadowOf(dialog()).clickOnItem(0)
            idle()
            press(AlertDialog.BUTTON_POSITIVE)
            answer(tail)
            assertEquals(text, message())
        }
    }

    @Test fun showsEmptyAndErrorMessagesAndClosesOnDisconnect() = run { menu ->
        WslTool.open(menu)
        listed()
        assertEquals("No WSL distributions are installed on the PC.", message())

        for ((status, text) in listOf(
            "wsl_unavailable" to "WSL is unavailable on the Windows Host.",
            "failed" to "Could not read the WSL distributions on the Windows Host."
        )) {
            press(AlertDialog.BUTTON_NEUTRAL)
            answer(""""status":"$status"""")
            assertEquals(text, message())
        }

        val last = dialog()
        menu.detach()
        assertFalse(last.isShowing)
    }
}
