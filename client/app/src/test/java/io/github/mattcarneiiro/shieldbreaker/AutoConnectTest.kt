package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.os.Bundle
import android.os.Looper
import android.view.View
import android.widget.EditText
import android.widget.TextView
import java.io.IOException
import java.net.InetAddress
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLPeerUnverifiedException
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.android.controller.ActivityController
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import org.robolectric.shadows.ShadowNetworkCapabilities

/** The screen with a connection that the test controls, so no socket is opened. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class AutoConnectTest {
    private class Connection(val wifi: InetAddress?, val events: LinkEvents) {
        val end = LinkedBlockingQueue<Exception>()
        fun fail(error: Exception = IOException("lost")) = end.put(error)
    }

    private class FakeLink : PcLink {
        private val opened = LinkedBlockingQueue<Connection>()
        override fun run(probe: ProbeConnection, wifi: InetAddress?, events: LinkEvents) {
            val connection = Connection(wifi, events)
            opened.put(connection)
            throw connection.end.take()
        }

        fun next(): Connection = requireNotNull(opened.poll(5, TimeUnit.SECONDS)) { "No connection attempt" }
    }

    private val link = FakeLink()
    private val choice get() = ConnectionChoice(RuntimeEnvironment.getApplication())

    private fun open(saved: Bundle? = null): ActivityController<MainActivity> {
        val controller = Robolectric.buildActivity(MainActivity::class.java)
        controller.get().link = link
        return if (saved == null) controller.setup() else controller.setup(saved)
    }

    private fun ActivityController<MainActivity>.text(id: Int) = get().findViewById<TextView>(id).text.toString()
    private fun ActivityController<MainActivity>.tap(id: Int) {
        get().findViewById<View>(id).performClick()
        idle()
    }

    private fun idle() = shadowOf(Looper.getMainLooper()).idle()

    private fun await(condition: () -> Boolean) {
        val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(5)
        while (true) {
            idle()
            if (condition()) return
            assertTrue("Timed out", System.nanoTime() < deadline)
            Thread.sleep(10)
        }
    }

    private fun joinWifi() {
        val manager = RuntimeEnvironment.getApplication().getSystemService(ConnectivityManager::class.java)
        val capabilities = ShadowNetworkCapabilities.newInstance()
        shadowOf(capabilities).addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
        shadowOf(capabilities).addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)
        shadowOf(manager).setNetworkCapabilities(requireNotNull(manager.activeNetwork), capabilities)
    }

    private fun submitAddress(address: String) {
        val dialog = ShadowAlertDialog.getLatestAlertDialog()
        dialog.findViewById<EditText>(android.R.id.edit).setText(address)
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
        idle()
    }

    @Test
    fun connectAsksOnceAndThenNeedsOneTap() {
        open().use { screen ->
            assertNull(choice.automatic)
            assertEquals("Connect", screen.text(R.id.wifi))
            screen.tap(R.id.wifi)
            submitAddress("192.168.1.10")
            val first = link.next()
            assertEquals(true, choice.automatic)
            assertEquals("192.168.1.10", choice.wifi?.hostAddress)
            screen.tap(R.id.wifi)
            assertEquals(false, choice.automatic)
            assertEquals("Disconnected", screen.text(R.id.connection))

            ShadowAlertDialog.reset()
            screen.tap(R.id.wifi)
            assertNull(ShadowAlertDialog.getLatestAlertDialog())
            assertEquals("Disconnect", screen.text(R.id.wifi))
            assertEquals(true, choice.automatic)
            link.next()
            assertNull(first.wifi)
        }
    }

    @Test
    fun theAddressCanBeChangedAndAnEmptyOneRemovesIt() {
        choice.automatic = false
        choice.wifi = WifiTarget.parse("192.168.1.10")
        open().use { screen ->
            screen.tap(R.id.pc_address)
            val input = ShadowAlertDialog.getLatestAlertDialog().findViewById<EditText>(android.R.id.edit)
            assertEquals("192.168.1.10", input.text.toString())
            submitAddress("10.0.0.7")
            assertEquals("10.0.0.7", choice.wifi?.hostAddress)
            assertFalse(screen.get().findViewById<View>(R.id.pc_address).isEnabled)
            screen.tap(R.id.wifi)
            screen.tap(R.id.pc_address)
            submitAddress("")
            assertNull(choice.wifi)
            assertEquals(true, choice.automatic)
        }
    }

    @Test
    fun comesBackWithoutATapAfterStopAndRecreationWithTheSameProject() {
        choice.automatic = true
        choice.project = "Notes"
        val saved = Bundle()
        open().use { screen ->
            // The first launch, and a tablet that was restarted.
            link.next().events.ready()
            screen.pause().stop()
            assertEquals("Connect", screen.text(R.id.wifi))
            // Screen off and on, or back after an hour.
            screen.restart().resume()
            assertEquals("Disconnect", screen.text(R.id.wifi))
            link.next()
            screen.saveInstanceState(saved).pause().stop()
        }
        RuntimeEnvironment.setQualifiers("land")
        open(saved).use { screen ->
            val connection = link.next()
            connection.events.ready()
            val requests = ProjectRequests()
            connection.events.projects(requests)
            assertEquals(ProjectCommand.Select("Notes"), requests.take())
            connection.events.projectReply(ProjectReply(listOf("Notes"), "Notes", ProjectStatus.SELECTED))
            assertEquals("Projects, selected: Notes", screen.get().findViewById<View>(R.id.projects).contentDescription)
            assertEquals("Notes", choice.project)
        }
    }

    @Test
    fun anUnavailableProjectIsForgotten() {
        choice.automatic = true
        choice.project = "Gone"
        open().use { screen ->
            val connection = link.next()
            val requests = ProjectRequests()
            connection.events.projects(requests)
            assertEquals(ProjectCommand.Select("Gone"), requests.take())
            connection.events.projectReply(ProjectReply(listOf("Notes"), null, ProjectStatus.UNAVAILABLE))
            assertNull(choice.project)
            assertNull(screen.get().findViewById<View>(R.id.projects).contentDescription)
        }
    }

    @Test
    fun disconnectStaysOffWhenTheAppOpensAgain() {
        choice.automatic = true
        open().use { screen ->
            link.next()
            screen.tap(R.id.wifi)
            screen.pause().stop().restart().resume()
            assertEquals("Connect", screen.text(R.id.wifi))
        }
        open().use { screen ->
            assertEquals("Connect", screen.text(R.id.wifi))
            assertEquals("Disconnected", screen.text(R.id.connection))
        }
    }

    @Test
    fun continuesOverWifiWhenTheCableSessionEndsAndTheHeaderNamesTheTransportInUse() {
        choice.automatic = true
        choice.wifi = WifiTarget.parse("192.168.1.10")
        joinWifi()
        open().use { screen ->
            val cable = link.next()
            assertNull(cable.wifi)
            cable.events.ready()
            await { screen.text(R.id.connection) == "USB · Connected" }
            cable.fail()
            await { screen.text(R.id.connection) == "Reconnecting…" }
            val unplugged = link.next()
            assertNull(unplugged.wifi)
            unplugged.fail()
            val wifi = link.next()
            assertEquals("192.168.1.10", wifi.wifi?.hostAddress)
            wifi.events.ready()
            await { screen.text(R.id.connection) == "Wi-Fi · Connected" }
        }
    }

    @Test
    fun aPairingErrorStopsTheAttemptsAndKeepsTheChoice() {
        choice.automatic = true
        open().use { screen ->
            link.next().fail(SSLPeerUnverifiedException("another pairing"))
            await { screen.text(R.id.wifi) == "Connect" }
            assertEquals("USB · Check pairing", screen.text(R.id.connection))
            assertEquals(true, choice.automatic)
            screen.pause().stop().restart().resume()
            assertEquals("Disconnect", screen.text(R.id.wifi))
            link.next()
        }
    }

    @Test
    fun aLostConnectionClosesDialogsAndNeverRepeatsTheAction() {
        choice.automatic = true
        open().use { screen ->
            val first = link.next()
            first.events.ready()
            val actions = RemoteActions()
            first.events.actions(actions)
            first.events.devQueue(DevQueue())
            screen.tap(R.id.increment_pc)
            screen.tap(R.id.dev_menu)
            val menu = ShadowAlertDialog.getLatestAlertDialog()
            assertTrue(menu.isShowing)
            first.fail()
            await { !menu.isShowing }
            val second = link.next()
            // The new connection starts with an empty queue and keeps the warning.
            second.events.ready()
            val fresh = RemoteActions()
            second.events.actions(fresh)
            assertNull(fresh.processNext(0) { error("Repeated the action") })
            val result = screen.get().findViewById<TextView>(R.id.action_result).text
            assertTrue(result.toString(), result.startsWith("Result unknown"))
        }
    }

    @Test
    fun aPreviousScreenReportsNothingToTheNewOne() {
        choice.automatic = true
        var late: LinkEvents? = null
        open().use { screen ->
            late = link.next().events
            screen.pause().stop()
        }
        open().use { screen ->
            link.next()
            val old = requireNotNull(late)
            old.ready()
            old.snapshot(HostSnapshot(Transport.USB, 5))
            idle()
            assertEquals("", screen.text(R.id.check_result))
        }
    }
}
