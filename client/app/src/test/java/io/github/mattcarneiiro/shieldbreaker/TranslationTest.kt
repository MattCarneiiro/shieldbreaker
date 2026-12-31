package io.github.mattcarneiiro.shieldbreaker

import java.io.File
import javax.xml.parsers.DocumentBuilderFactory
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.w3c.dom.Element

/**
 * Every strings*.xml has a Portuguese file beside it with the same names and the same format markers. Only names and
 * symbols say translatable="false", and they appear in the default file alone.
 */
class TranslationTest {
    private val files = File("src").listFiles()!!.flatMap { sources ->
        File(sources, "res/values").listFiles { file -> file.name.matches(Regex("strings.*\\.xml")) }?.toList().orEmpty()
    }

    private fun translation(file: File) = File(file.parentFile!!.parentFile, "values-pt/${file.name}")

    @Test fun findsTheStringsOfTheApp() = assertTrue(files.any { it.path.replace('\\', '/').endsWith("main/res/values/strings.xml") })

    @Test fun bothLanguagesHaveTheSameEntries() {
        for (file in files) {
            val expected = read(file).filterValues { it.translatable }
            val portuguese = translation(file)
            if (expected.isEmpty() && !portuguese.exists()) continue
            assertTrue("$portuguese is missing", portuguese.exists())
            assertEquals("Entries of $portuguese", expected.keys.sorted(), read(portuguese).keys.sorted())
        }
    }

    @Test fun bothLanguagesHaveTheSameFormatMarkers() {
        for (file in files.filter { translation(it).exists() }) {
            val portuguese = read(translation(file))
            for ((name, entry) in read(file)) {
                val other = portuguese[name] ?: continue
                if (name.startsWith("plurals/")) {
                    assertTrue("$name needs one and other", other.texts.keys.containsAll(listOf("one", "other")))
                    for ((quantity, text) in other.texts)
                        assertEquals("$name $quantity", markers(entry.texts.getValue("other")), markers(text))
                } else {
                    assertEquals("Items of $name", entry.texts.keys, other.texts.keys)
                    for ((item, text) in other.texts) assertEquals(name, markers(entry.texts.getValue(item)), markers(text))
                }
            }
        }
    }

    @Test fun portugueseFilesHaveNoDefaultFileMissing() {
        for (file in files.map(::translation).map { it.parentFile!! }.distinct()) {
            for (translated in file.listFiles { found -> found.name.matches(Regex("strings.*\\.xml")) }.orEmpty())
                assertTrue("$translated has no default", File(file.parentFile, "values/${translated.name}").exists())
        }
    }

    private class Entry(val translatable: Boolean, val texts: Map<String, String>)

    /** The strings, plurals and arrays of one file, by kind and name. */
    private fun read(file: File): Map<String, Entry> {
        val root = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(file).documentElement
        val entries = linkedMapOf<String, Entry>()
        for (element in root.elements()) {
            val kind = element.tagName
            if (kind != "string" && kind != "plurals" && kind != "string-array") continue
            val name = "$kind/${element.getAttribute("name")}"
            val texts = if (kind == "string") mapOf("" to element.textContent)
                else element.elements().mapIndexed { index, item ->
                    (if (kind == "plurals") item.getAttribute("quantity") else "$index") to item.textContent
                }.toMap()
            assertTrue("$name is twice in $file", entries.put(name,
                Entry(element.getAttribute("translatable") != "false", texts)) == null)
        }
        return entries
    }

    private fun Element.elements() = (0 until childNodes.length).mapNotNull { childNodes.item(it) as? Element }

    /** The order in a sentence may change, so the markers are compared without it. */
    private fun markers(text: String) =
        Regex("%(\\d+\\$)?[-#+ 0,(]*\\d*(\\.\\d+)?[a-zA-Z%]").findAll(text).map { it.value }.sorted().toList()
}
