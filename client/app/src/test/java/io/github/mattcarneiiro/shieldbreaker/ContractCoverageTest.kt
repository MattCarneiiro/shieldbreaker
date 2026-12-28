package io.github.mattcarneiiro.shieldbreaker

import java.io.File
import org.junit.Assert.*
import org.junit.Test

/**
 * The other tests build each request and read each acknowledgement with the real client code. This one fails when an
 * example of contracts/v1 has no test that loads it, so a new message can't arrive without one.
 */
class ContractCoverageTest {
    // Kept for older clients. This client always asks for feedback, so it can't build the plain counter request.
    private val neverSent = setOf("execute")

    @Test fun everyContractExampleIsUsedByATest() {
        // Unit tests run in the app module.
        val examples = File("../../contracts/v1").listFiles().orEmpty().map { it.name }
            .filter { it.endsWith(".json") && !it.endsWith(".schema.json") }
            .map { it.removeSuffix(".json") }
        assertTrue("No examples found", examples.size > 1)

        val tests = File("src/test/java").walk()
            .filter { it.extension == "kt" && it.name != "ContractCoverageTest.kt" }
            .joinToString("\n") { it.readText() }
        fun used(name: String) = "fixture(\"$name\")" in tests || "compact(\"$name\")" in tests ||
            "\"/$name.json\"" in tests
        val missing = examples.filterNot { it in neverSent || used(it) }.sorted()
        assertEquals("Examples without a test", emptyList<String>(), missing)
    }
}
