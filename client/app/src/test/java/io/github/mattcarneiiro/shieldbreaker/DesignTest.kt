package io.github.mattcarneiiro.shieldbreaker

import com.google.gson.JsonObject
import com.google.gson.JsonParser
import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

/** The colors and drawings of the app are the output of design/build.py. This finds a change on only one side. */
class DesignTest {
    private val design = generateSequence(File("").absoluteFile) { it.parentFile }.map { File(it, "design") }
        .first { File(it, "tokens.json").exists() }
    private val resources = File(design.parentFile, "client/app/src/main/res")

    @Test
    fun theColorsAreTheTokens() {
        val tokens = read("tokens.json")
        val expected = listOf("color" to "", "contrast" to "contrast_").flatMap { (group, prefix) ->
            tokens.getAsJsonObject(group).entrySet().map { "$prefix${it.key}" to it.value.asString }
        }.toMap()
        val actual = Regex("""<color name="(\w+)">(#\w+)</color>""").findAll(File(resources, "values/tokens.xml").readText())
            .associate { it.groupValues[1] to it.groupValues[2] }
        assertEquals(expected, actual)
    }

    @Test
    fun theDrawingsAreTheShapes() {
        val glyphs = read("shapes.json").getAsJsonObject("glyphs")
        // Only the Windows program shows this one.
        val expected = glyphs.keySet() - "down"
        val drawables = File(resources, "drawable").listFiles()!!.filter { it.name.startsWith("glyph_") }
        assertEquals(expected, drawables.map { it.nameWithoutExtension.removePrefix("glyph_") }.toSet())
        for (name in expected) {
            val drawing = File(resources, "drawable/glyph_$name.xml").readText()
            for (part in listOf("lit", "dim")) {
                val path = glyphs.getAsJsonObject(name).getAsJsonArray(part).joinToString(" ") { polygon ->
                    polygon.asJsonArray.joinToString(" L", "M", " Z") { point -> point.asJsonArray.joinToString(",") { it.asString } }
                }
                assertTrue("$name $part", drawing.contains("android:pathData=\"$path\""))
            }
        }
    }

    private fun read(name: String): JsonObject = JsonParser.parseString(File(design, name).readText()).asJsonObject
}
