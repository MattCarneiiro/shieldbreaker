package io.github.mattcarneiiro.shieldbreaker

import com.google.gson.Strictness
import com.google.gson.stream.JsonReader
import com.google.gson.stream.JsonToken
import com.google.gson.stream.JsonWriter
import com.google.gson.stream.MalformedJsonException
import java.io.IOException
import java.io.StringReader
import java.io.StringWriter
import java.nio.ByteBuffer

/**
 * The portable layout format. It holds names, action IDs, widget IDs and the theme only.
 * Local page IDs, pairing, installation and connection data never enter the file.
 */
internal object DeckLayoutFile {
    const val MAX_BYTES = 256 * 1024
    const val MAX_PAGES = 64
    const val MAX_BUTTONS = 64
    private const val FORMAT = "shieldbreaker-layout"

    class Content(val pages: DeckPages, val theme: DeckTheme)
    private class Page(val name: String, val buttons: List<Pair<String, RemoteAction>>, val widgets: List<DeckWidget>)

    /** Returns null when the layout exceeds a file limit, so every exported file can be imported. */
    fun encode(pages: DeckPages, theme: DeckTheme): ByteArray? {
        val text = StringWriter()
        JsonWriter(text).use { json ->
            json.setIndent("  ")
            json.beginObject()
            json.name("format").value(FORMAT)
            json.name("version").value(1)
            json.name("theme").value(theme.id)
            // Page names are unique, so the file needs no local page IDs. Null selects Home.
            json.name("selectedPage").value(pages.selected.takeIf { it != pages.home }?.name)
            json.name("pages").beginArray()
            for (page in pages.pages.drop(1)) {
                json.beginObject()
                json.name("name").value(page.name)
                json.name("buttons").beginArray()
                for (button in pages.buttonsOn(page)) {
                    json.beginObject().name("name").value(button.name).name("action").value(button.action.id).endObject()
                }
                json.endArray()
                json.name("widgets").beginArray()
                pages.widgetsOn(page).forEach { json.value(it.id) }
                json.endArray().endObject()
            }
            json.endArray().endObject()
        }
        val bytes = text.toString().toByteArray()
        return bytes.takeIf { decode(it, pages.home.name) != null }
    }

    /** Any error rejects the whole file. Page and button names go through the same calls as the editor. */
    fun decode(bytes: ByteArray, homeName: String): Content? {
        if (bytes.size > MAX_BYTES) return null
        return try {
            // Windows editors may add a byte order mark.
            val text = Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes)).toString().removePrefix("\uFEFF")
            JsonReader(StringReader(text)).use { json ->
                json.strictness = Strictness.STRICT
                read(json, homeName).also { ensure(json.peek() == JsonToken.END_DOCUMENT) }
            }
        } catch (_: IOException) {
            null // Invalid UTF-8, malformed JSON or a value outside the format.
        } catch (_: IllegalStateException) {
            null // A JSON value of the wrong type.
        } catch (_: NumberFormatException) {
            null // Invalid Unicode escape.
        }
    }

    private fun read(json: JsonReader, homeName: String): Content {
        var theme = DeckTheme.ORIGINAL
        var selected: String? = null
        var entries = emptyList<Page>()
        json.fields("format", "version", "theme", "selectedPage", "pages") { field ->
            when (field) {
                "format" -> ensure(json.string() == FORMAT)
                "version" -> ensure(json.peek() == JsonToken.NUMBER && json.nextString() == "1")
                "theme" -> theme = known(DeckTheme.entries, json.string()) { it.id }
                "selectedPage" -> if (json.peek() == JsonToken.NULL) json.nextNull() else selected = json.string().trim()
                "pages" -> entries = json.items(MAX_PAGES) { page(json) }
            }
        }
        val pages = DeckPages(null, homeName)
        for (entry in entries) {
            ensure(entry.name.trim().length <= DeckPages.MAX_PAGE_NAME && pages.restore(entry.name))
            for ((name, action) in entry.buttons) ensure(pages.saveButton(null, name, action))
            for (widget in entry.widgets) ensure(pages.addWidget(widget))
        }
        val target = if (selected == null) pages.home else pages.pages.drop(1).find { it.name == selected }
        pages.select(target ?: throw MalformedJsonException("Unknown selected page"))
        return Content(pages, theme)
    }

    private fun page(json: JsonReader): Page {
        var name = ""
        var buttons = emptyList<Pair<String, RemoteAction>>()
        var widgets = emptyList<DeckWidget>()
        json.fields("name", "buttons", "widgets") { field ->
            when (field) {
                "name" -> name = json.string()
                "buttons" -> buttons = json.items(MAX_BUTTONS) { button(json) }
                "widgets" -> widgets = json.items(DeckWidget.entries.size) {
                    known(DeckWidget.entries, json.string()) { it.id }
                }
            }
        }
        return Page(name, buttons, widgets)
    }

    private fun button(json: JsonReader): Pair<String, RemoteAction> {
        var name = ""
        var action = RemoteAction.INCREMENT
        json.fields("name", "action") { field ->
            if (field == "name") name = json.string()
            else action = known(RemoteAction.entries, json.string()) { it.id }
        }
        return name to action
    }

    /** Requires each field exactly once and nothing else. */
    private fun JsonReader.fields(vararg names: String, read: (String) -> Unit) {
        val seen = mutableSetOf<String>()
        beginObject()
        while (hasNext()) {
            val name = nextName()
            ensure(name in names && seen.add(name))
            read(name)
        }
        endObject()
        ensure(seen.size == names.size)
    }

    private fun <T> JsonReader.items(limit: Int, read: () -> T): List<T> {
        val list = mutableListOf<T>()
        beginArray()
        while (hasNext()) {
            ensure(list.size < limit)
            list.add(read())
        }
        endArray()
        return list
    }

    // Gson's nextString also accepts numbers.
    private fun JsonReader.string(): String {
        ensure(peek() == JsonToken.STRING)
        return nextString()
    }

    private fun <T> known(entries: List<T>, value: String, id: (T) -> String): T =
        entries.find { id(it) == value } ?: throw MalformedJsonException("Unknown ID")

    private fun ensure(valid: Boolean) {
        if (!valid) throw MalformedJsonException("Invalid layout file")
    }
}
