package io.github.mattcarneiiro.shieldbreaker

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class WifiTargetTest {
    @Test
    fun acceptsPrivateLiterals() {
        for (address in listOf("10.0.0.1", "172.16.1.2", "172.31.255.254", "192.168.1.1")) {
            assertEquals(address, WifiTarget.parse(address)?.hostAddress)
        }
    }

    @Test
    fun rejectsOtherRangesAndAmbiguousForms() {
        for (address in listOf("", "host", "127.0.0.1", "8.8.8.8", "172.32.1.1", "169.254.1.2",
            "10.1", "010.1.0.1", "10.0.1.256", "::1", "10.0.0.1:38472", "10.0.0.-1")) {
            assertNull(address, WifiTarget.parse(address))
        }
    }
}
