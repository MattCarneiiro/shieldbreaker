package io.github.mattcarneiiro.shieldbreaker

import java.util.concurrent.Semaphore
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class SmallRequestsTest {
    private class Ask(name: String) : DevRequest<String>("ask", mapOf("name" to name)) {
        override fun read(status: String, data: Map<String, Any?>?) = status
    }

    @Test fun aNewerRequestReplacesTheWaitingOneAndTheOrderStays() {
        val wake = Semaphore(0)
        val requests = SmallRequests(wake)
        assertTrue(requests.isEmpty)
        requests.submit("level", Ask("one")) {}
        requests.submit("list", Ask("two")) {}
        requests.submit("level", Ask("three")) {}
        assertEquals(3, wake.availablePermits())
        val names = generateSequence { requests.take() }
            .map { Regex("\"name\":\"(\\w+)\"").find(it.encode().decodeToString())!!.groupValues[1] }.toList()
        assertEquals(listOf("three", "two"), names)
        assertNull(requests.take())
    }
}
