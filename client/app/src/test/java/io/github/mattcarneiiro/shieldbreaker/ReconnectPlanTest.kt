package io.github.mattcarneiiro.shieldbreaker

import java.net.InetAddress
import org.junit.Assert.assertEquals
import org.junit.Test

class ReconnectPlanTest {
    private val address = InetAddress.getByAddress(byteArrayOf(10, 0, 0, 5))

    @Test
    fun usbComesFirstAndWifiNeedsAnAddressAndAWifiNetwork() {
        assertEquals(listOf(Route.Usb), ReconnectPlan().round())
        assertEquals(listOf(Route.Usb), ReconnectPlan(null) { true }.round())
        var onWifi = false
        val plan = ReconnectPlan(address) { onWifi }
        assertEquals(listOf(Route.Usb), plan.round())
        onWifi = true
        assertEquals(listOf(Route.Usb, Route.Wifi(address)), plan.round())
        onWifi = false
        assertEquals(listOf(Route.Usb), plan.round())
    }

    @Test
    fun pausesDoubleUpToThirtySecondsUntilASessionWorks() {
        val plan = ReconnectPlan()
        assertEquals(listOf(1000L, 2000L, 4000L, 8000L, 16000L, 30000L, 30000L), List(7) { plan.nextPause() })
        plan.connected()
        assertEquals(1000L, plan.nextPause())
        assertEquals(2000L, plan.nextPause())
    }
}
