package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Looper
import android.view.View
import android.widget.TextView
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import org.robolectric.shadows.ShadowToast

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class LayoutTransferTest {
    private val example = requireNotNull(javaClass.getResource("/deck_layout.json")).readText()
        .replace("\r\n", "\n") // Git may check the example out with Windows line endings.
    private val file = Uri.parse("content://layout.test/file")

    @Test fun readsTheContractExampleAndRoundTripsEveryItem() {
        val content = requireNotNull(decode(example))
        assertEquals(DeckTheme.HIGH_CONTRAST, content.theme)
        assertEquals(listOf("Home", "Work", "Play"), content.pages.pages.map { it.name })
        assertEquals("Work", content.pages.selected.name)
        assertEquals(listOf(DeckButton("Count", RemoteAction.INCREMENT),
            DeckButton("Notes", RemoteAction.OPEN_NOTEPAD)), content.pages.buttons)
        assertEquals(listOf(DeckWidget.UPTIME, DeckWidget.CLOCK), content.pages.widgets)

        val pages = DeckPages(null, "Home")
        pages.create("Ação / \"1\" \uD83C\uDFAE")
        for (action in RemoteAction.entries) assertTrue(pages.saveButton(null, action.id, action))
        DeckWidget.entries.forEach { pages.addWidget(it) }
        pages.create("Empty")
        pages.select(pages.home)
        val copy = requireNotNull(DeckLayoutFile.decode(
            requireNotNull(DeckLayoutFile.encode(pages, DeckTheme.ORIGINAL)), "Home"))
        assertEquals(DeckTheme.ORIGINAL, copy.theme)
        assertEquals(copy.pages.home, copy.pages.selected)
        assertEquals(describe(pages), describe(copy.pages))
    }

    @Test fun fileHoldsOnlyLayoutFieldsAndNoLocalPageIds() {
        val pages = requireNotNull(decode(example)).pages
        val text = String(requireNotNull(DeckLayoutFile.encode(pages, DeckTheme.ORIGINAL)))
        val names = Regex("\"(\\w+)\":").findAll(text).map { it.groupValues[1] }.toSet()
        assertEquals(setOf("format", "version", "theme", "selectedPage", "pages", "name", "buttons", "widgets",
            "action"), names)
        for (page in pages.pages.drop(1)) assertFalse(text.contains(page.id))
    }

    @Test fun trimsNamesAndAcceptsAByteOrderMark() {
        val content = requireNotNull(decode("\uFEFF" + example
            .replace("\"name\": \"Work\"", "\"name\": \" Work \"").replace("\"Count\"", "\"  Count \"")))
        assertEquals("Work", content.pages.selected.name)
        assertEquals("Count", content.pages.buttons.first().name)
    }

    @Test fun acceptsWindowsLineEndings() {
        assertEquals(describe(requireNotNull(decode(example)).pages),
            describe(requireNotNull(decode(example.replace("\n", "\r\n"))).pages))
    }

    @Test fun rejectsTheWholeFileOnAnyInvalidPart() {
        fun edit(from: String, to: String): String {
            assertTrue(from, example.contains(from))
            return example.replaceFirst(from, to)
        }
        val invalid = mapOf(
            "empty" to "",
            "not JSON" to "layout",
            "wrong root" to "[]",
            "truncated" to example.trimEnd().dropLast(1),
            "trailing data" to "$example{}",
            "comment" to "// note\n$example",
            "format" to edit("shieldbreaker-layout", "other"),
            "version" to edit("\"version\": 1", "\"version\": 2"),
            "text version" to edit("\"version\": 1", "\"version\": \"1\""),
            "decimal version" to edit("\"version\": 1", "\"version\": 1.0"),
            "theme" to edit("high_contrast", "future"),
            "null theme" to edit("\"high_contrast\"", "null"),
            "missing field" to edit("\"theme\": \"high_contrast\",", ""),
            "extra field" to edit("\"version\": 1", "\"version\": 1, \"installationId\": \"x\""),
            "duplicate field" to edit("\"version\": 1", "\"version\": 1, \"version\": 1"),
            "unknown selection" to edit("\"selectedPage\": \"Work\"", "\"selectedPage\": \"Missing\""),
            "home selected by name" to edit("\"selectedPage\": \"Work\"", "\"selectedPage\": \"Home\""),
            "pages type" to edit("\"pages\": [", "\"pages\": {}, \"other\": ["),
            "page type" to edit("\"pages\": [", "\"pages\": [1,"),
            "blank page" to edit("\"Play\"", "\"  \""),
            "duplicate page" to edit("\"Play\"", "\" work\""),
            "long page" to edit("\"Play\"", "\"${"p".repeat(65)}\""),
            "numeric page" to edit("\"Play\"", "5"),
            "missing page field" to edit(",\n      \"widgets\": []", ""),
            "blank button" to edit("\"Count\"", "\" \""),
            "long button" to edit("\"Count\"", "\"${"b".repeat(25)}\""),
            "duplicate button" to edit("\"Notes\"", "\"count \""),
            "numeric button" to edit("\"Count\"", "5"),
            "extra button field" to edit("\"name\": \"Count\"", "\"name\": \"Count\", \"path\": \"C:/x\""),
            "unknown action" to edit("app.notepad", "app.missing"),
            "action case" to edit("app.notepad", "App.Notepad"),
            "unknown widget" to edit("\"clock\"", "\"weather\""),
            "duplicate widget" to edit("\"clock\"", "\"uptime\"")
        )
        for ((reason, text) in invalid) assertNull(reason, decode(text))
        assertNull(DeckLayoutFile.decode(byteArrayOf(0xC3.toByte(), 0x28), "Home"))
    }

    /** The file doesn't depend on the language of the tablet that made it or reads it. */
    @Test fun aPageMayHaveTheNameThatHomeHasInThisLanguage() {
        val pages = DeckPages(null, "Home")
        assertTrue(pages.create("Início"))
        val bytes = requireNotNull(DeckLayoutFile.encode(pages, DeckTheme.ORIGINAL))
        val content = requireNotNull(DeckLayoutFile.decode(bytes, "Início"))
        assertEquals(listOf("Início", "Início"), content.pages.pages.map { it.name })
        assertEquals(content.pages.pages[1], content.pages.selected)
        assertArrayEquals(bytes, DeckLayoutFile.encode(content.pages, DeckTheme.ORIGINAL))
    }

    @Test fun enforcesSizeLimitsOnImportAndExport() {
        fun layout(pages: Int, buttons: Int) = DeckPages(null, "Home").apply {
            repeat(pages) { page ->
                create("Page $page")
                repeat(buttons) { saveButton(null, "Button $it", RemoteAction.FIND) }
            }
        }
        assertNotNull(DeckLayoutFile.encode(layout(DeckLayoutFile.MAX_PAGES, 1), DeckTheme.ORIGINAL))
        assertNull(DeckLayoutFile.encode(layout(DeckLayoutFile.MAX_PAGES + 1, 0), DeckTheme.ORIGINAL))
        assertNotNull(DeckLayoutFile.encode(layout(1, DeckLayoutFile.MAX_BUTTONS), DeckTheme.ORIGINAL))
        assertNull(DeckLayoutFile.encode(layout(1, DeckLayoutFile.MAX_BUTTONS + 1), DeckTheme.ORIGINAL))
        val largest = example.padEnd(DeckLayoutFile.MAX_BYTES)
        assertNotNull(decode(largest))
        assertNull(decode("$largest "))
    }

    @Test fun exportWritesTheCurrentLayoutToThePickedFile() {
        store()
        launch { activity ->
            val output = ByteArrayOutputStream()
            shadowOf(activity.contentResolver).registerOutputStream(file, output)
            val request = pick(activity, 0)
            assertEquals(Intent.ACTION_CREATE_DOCUMENT, request.intent.action)
            assertEquals("application/json", request.intent.type)
            assertTrue(request.intent.hasCategory(Intent.CATEGORY_OPENABLE))
            assertEquals("shieldbreaker-layout.json", request.intent.getStringExtra(Intent.EXTRA_TITLE))
            answer(activity, request.intent)
            waitFor { ShadowToast.getTextOfLatestToast() == "Layout exported." }
            val content = requireNotNull(DeckLayoutFile.decode(output.toByteArray(), "Home"))
            assertEquals(DeckTheme.HIGH_CONTRAST, content.theme)
            assertEquals("Current", content.pages.selected.name)
        }
    }

    @Test fun importReplacesTheSavedLayoutOnlyAfterConfirmation() {
        store()
        launch { activity ->
            for (accept in listOf(false, true)) {
                shadowOf(activity.contentResolver).registerInputStream(file, example.byteInputStream())
                val request = pick(activity, 1)
                assertEquals(Intent.ACTION_OPEN_DOCUMENT, request.intent.action)
                assertTrue(request.intent.hasCategory(Intent.CATEGORY_OPENABLE))
                val before = ShadowAlertDialog.getLatestAlertDialog()
                answer(activity, request.intent)
                waitFor { ShadowAlertDialog.getLatestAlertDialog() !== before }
                val confirmation = ShadowAlertDialog.getLatestAlertDialog()
                val message = shadowOf(confirmation).message.toString()
                assertTrue(message, message.startsWith("Pages in the file: 2\nButtons: 2\nWidgets: 2\n"))
                assertEquals("Current", title(activity))
                confirmation.getButton(if (accept) AlertDialog.BUTTON_POSITIVE else AlertDialog.BUTTON_NEGATIVE)
                    .performClick()
                idle()
                assertEquals(if (accept) "Work" else "Current", title(activity))
            }
            assertEquals("Count", (activity.tiles.getChildAt(0) as TextView).text)
            assertFalse(activity.tiles.getChildAt(0).isEnabled)
            assertEquals(DeckTheme.HIGH_CONTRAST, DeckTheme.current)
        }
        launch { assertEquals("Work", title(it)) }
    }

    @Test fun invalidUnreadableAndCancelledImportsKeepTheLayout() {
        store()
        launch { activity ->
            val saved = savedLayout()
            shadowOf(activity.contentResolver).registerInputStream(file, "{}".byteInputStream())
            val request = pick(activity, 1).intent
            answer(activity, request)
            waitFor { message()?.startsWith("This file is not a valid layout") == true }

            val broken = object : InputStream() {
                override fun read(): Int = throw IOException()
            }
            shadowOf(activity.contentResolver).registerInputStream(file, broken)
            answer(activity, pick(activity, 1).intent)
            waitFor { message()?.startsWith("Could not read the file") == true }

            val dialog = pick(activity, 1).let { request ->
                val shown = ShadowAlertDialog.getLatestAlertDialog()
                shadowOf(activity).receiveResult(request.intent, Activity.RESULT_CANCELED, null)
                idle()
                shown
            }
            assertSame(dialog, ShadowAlertDialog.getLatestAlertDialog())
            assertEquals("Current", title(activity))
            assertEquals(saved, savedLayout())
        }
    }

    @Test fun failedExportReportsAndKeepsTheLayout() {
        store()
        launch { activity ->
            shadowOf(activity.contentResolver).registerOutputStream(file, object : OutputStream() {
                override fun write(b: Int) = throw IOException()
            })
            val saved = savedLayout()
            answer(activity, pick(activity, 0).intent)
            waitFor { message()?.startsWith("Could not write the file") == true }
            assertNull(ShadowToast.getLatestToast())
            assertEquals(saved, savedLayout())
        }
    }

    @Test fun layoutControlIsFocusableInTheSettings() = launch { activity ->
        val control = activity.findViewById<View>(R.id.layout_file)
        assertFalse(control.isShown)
        activity.findViewById<View>(R.id.open_tools).performClick()
        assertTrue(control.isShown && control.isFocusable)
        activity.findViewById<View>(R.id.back_to_deck).performClick()
        assertFalse(control.isShown)
    }

    private fun decode(text: String) = DeckLayoutFile.decode(text.toByteArray(), "Home")

    private fun describe(pages: DeckPages) =
        pages.pages.map { Triple(it.name, pages.buttonsOn(it), pages.widgetsOn(it)) }

    private fun store() = DeckLayoutStore(RuntimeEnvironment.getApplication())
        .save(DeckPages(null, "Home").apply { create("Current") }, DeckTheme.HIGH_CONTRAST)

    private fun savedLayout() = RuntimeEnvironment.getApplication()
        .getSharedPreferences("deck_layout", Context.MODE_PRIVATE).getString("layout", null)

    private fun launch(check: (MainActivity) -> Unit) {
        Robolectric.buildActivity(MainActivity::class.java).setup().use { check(it.get()) }
    }

    /** Opens the Layout dialog, picks an entry and returns the request sent to the system picker. */
    private fun pick(activity: Activity, item: Int) = run {
        activity.findViewById<View>(R.id.layout_file).performClick()
        shadowOf(ShadowAlertDialog.getLatestAlertDialog()).clickOnItem(item)
        idle()
        requireNotNull(shadowOf(activity).nextStartedActivityForResult)
    }

    private fun answer(activity: Activity, request: Intent) =
        shadowOf(activity).receiveResult(request, Activity.RESULT_OK, Intent().setData(file))

    private fun title(activity: Activity) = activity.findViewById<TextView>(R.id.deck_title).text

    private fun message() = shadowOf(ShadowAlertDialog.getLatestAlertDialog()).message?.toString()

    private fun idle() = shadowOf(Looper.getMainLooper()).idle()

    // File access runs on a worker thread and reports back through the main looper.
    private fun waitFor(condition: () -> Boolean) {
        val deadline = System.nanoTime() + 5_000_000_000
        while (true) {
            idle()
            if (condition()) return
            assertTrue("Timed out", System.nanoTime() < deadline)
            Thread.sleep(10)
        }
    }
}
