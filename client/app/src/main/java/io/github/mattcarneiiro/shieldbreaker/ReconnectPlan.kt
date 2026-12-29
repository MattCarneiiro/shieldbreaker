package io.github.mattcarneiiro.shieldbreaker

import java.net.InetAddress

/** One way to reach the paired PC. */
internal sealed interface Route {
    data object Usb : Route
    data class Wifi(val address: InetAddress) : Route
}

/**
 * What to try and when. A round tries each way once, USB first, without waiting in between.
 * A round that ends without a working session waits before the next one.
 */
internal class ReconnectPlan(private val wifi: InetAddress? = null, private val onWifi: () -> Boolean = { false }) {
    private var delay = FIRST_MILLIS

    /** Read for each round, because the tablet can join or leave Wi-Fi at any time. */
    fun round(): List<Route> = listOfNotNull(Route.Usb, wifi?.takeIf { onWifi() }?.let(Route::Wifi))

    fun connected() {
        delay = FIRST_MILLIS
    }

    fun nextPause(): Long = delay.also { delay = minOf(delay * 2, MAX_MILLIS) }

    private companion object {
        const val FIRST_MILLIS = 1_000L
        const val MAX_MILLIS = 30_000L
    }
}
