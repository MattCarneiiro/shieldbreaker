package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.app.AlertDialog
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.text.InputFilter
import android.text.InputType
import android.widget.EditText
import java.net.InetAddress
import android.os.Bundle
import android.content.res.ColorStateList
import android.widget.Button
import android.widget.ProgressBar
import android.widget.TextView
import kotlin.concurrent.thread

class MainActivity : Activity() {
    private val tested = mutableSetOf<Pad>()
    private lateinit var buttons: Map<Pad, PadButton>
    private lateinit var progress: ProgressBar
    private lateinit var label: TextView
    private lateinit var reset: Button
    private lateinit var connection: TextView
    private lateinit var connectionButtons: List<Button>
    private var activeProbe: ProbeConnection? = null
    private var lastAddress = ""

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)

        connection = findViewById(R.id.connection)
        connectionButtons = listOf(R.id.test_usb, R.id.identify, R.id.pair, R.id.verify, R.id.wifi)
            .map { findViewById(it) }
        findViewById<Button>(R.id.wifi).setOnClickListener { wifiDialog() }
        findViewById<Button>(R.id.test_usb).setOnClickListener { checkConnection(Action.HELLO) }
        findViewById<Button>(R.id.identify).setOnClickListener { checkConnection(Action.IDENTIFY) }
        findViewById<Button>(R.id.verify).setOnClickListener { checkConnection(Action.VERIFY) }
        findViewById<Button>(R.id.pair).setOnClickListener { pairingDialog() }

        val restored = savedInstanceState?.getStringArray(STATE_PADS).orEmpty()
        Pad.entries.filterTo(tested) { it.name in restored }

        progress = findViewById(R.id.progress)
        progress.max = Pad.entries.size
        label = findViewById(R.id.progress_label)
        reset = findViewById(R.id.reset)
        reset.setOnClickListener {
            tested.clear()
            render()
        }
        buttons = Pad.entries.associateWith { pad ->
            findViewById<PadButton>(pad.viewId).apply {
                bind(pad)
                setOnClickListener {
                    if (tested.add(pad)) render()
                }
            }
        }
        render()
    }

    private enum class Action { HELLO, IDENTIFY, PREPARE, VERIFY, FORGET, WIFI }

    private fun wifiDialog() {
        val input = EditText(this).apply {
            id = android.R.id.edit
            setHint(R.string.wifi_hint)
            inputType = InputType.TYPE_CLASS_PHONE
            filters = arrayOf(InputFilter.LengthFilter(15))
            setText(lastAddress)
            selectAll()
        }
        val dialog = AlertDialog.Builder(this)
            .setTitle(R.string.wifi_title)
            .setMessage(R.string.wifi_info)
            .setView(input)
            .setNegativeButton(android.R.string.cancel, null)
            .setPositiveButton(R.string.verify, null)
            .show()
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
            val address = WifiTarget.parse(input.text.toString())
            if (address == null) {
                input.error = getString(R.string.wifi_invalid)
            } else {
                lastAddress = input.text.toString()
                dialog.dismiss()
                checkConnection(Action.WIFI, address)
            }
        }
    }

    private fun pairingDialog() {
        AlertDialog.Builder(this)
            .setTitle(R.string.pair)
            .setMessage(R.string.pair_info)
            .setPositiveButton(R.string.prepare) { _, _ -> checkConnection(Action.PREPARE) }
            .setNegativeButton(android.R.string.cancel, null)
            .setNeutralButton(R.string.forget) { _, _ ->
                AlertDialog.Builder(this)
                    .setMessage(R.string.confirm_forget)
                    .setPositiveButton(R.string.forget) { _, _ -> checkConnection(Action.FORGET) }
                    .setNegativeButton(android.R.string.cancel, null).show()
            }.show()
    }

    private fun checkConnection(action: Action, address: InetAddress? = null) {
        if (activeProbe != null) return
        val probe = ProbeConnection()
        activeProbe = probe
        connectionButtons.forEach { it.isEnabled = false }
        val checking = if (action == Action.WIFI) R.string.wifi_checking else R.string.checking
        showStatus(getString(checking), R.color.secondary)
        thread(name = "Connection test") {
            val message = try {
                probe.use { perform(action, it, address) }
            } catch (_: WifiUnavailable) {
                runOnUiThread { finishProbe(probe, getString(R.string.wifi_unavailable), R.color.amber) }
                return@thread
            } catch (_: java.io.IOException) {
                if (action == Action.IDENTIFY) {
                    runOnUiThread { finishProbe(probe, getString(R.string.identity_error), R.color.amber) }
                    return@thread
                }
                null
            } catch (_: Exception) {
                null
            }
            val error = when (action) {
                Action.HELLO -> R.string.failed
                Action.IDENTIFY -> R.string.failed
                Action.VERIFY -> R.string.unverified
                Action.WIFI -> R.string.wifi_failed
                else -> R.string.pairing_error
            }
            runOnUiThread {
                finishProbe(probe, message ?: getString(error), if (message == null) R.color.amber else R.color.lime)
            }
        }
    }

    private class WifiUnavailable : java.io.IOException()

    private fun perform(action: Action, probe: ProbeConnection, address: InetAddress?): String? = when (action) {
        Action.WIFI -> {
            val manager = getSystemService(ConnectivityManager::class.java)
            val network = manager.activeNetwork ?: throw WifiUnavailable()
            val caps = manager.getNetworkCapabilities(network) ?: throw WifiUnavailable()
            if (!caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) ||
                !caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)) throw WifiUnavailable()
            val tls = UsbPairing(noBackupFilesDir).socketFactory()
            probe.verifyWifi(requireNotNull(address), tls) { network.bindSocket(it) }
                ?.let { getString(R.string.wifi_verified) }
        }
        Action.PREPARE -> {
            UsbPairing(noBackupFilesDir).prepare()
            getString(R.string.prepared)
        }
        Action.FORGET -> {
            UsbPairing(noBackupFilesDir).forget()
            getString(R.string.forgotten)
        }
        Action.VERIFY -> {
            val factory = UsbPairing(noBackupFilesDir).socketFactory()
            probe.exchange(ProbeRequest(), factory)?.let { getString(R.string.paired) }
        }
        Action.HELLO -> probe.exchange(ProbeRequest())?.let { getString(R.string.passed) }
        Action.IDENTIFY -> {
            val id = InstallationIdentity.load(noBackupFilesDir)
            val number = probe.exchange(ProbeRequest(installationId = id))?.deviceNumber
            number?.let { getString(R.string.device_number, it) }
        }
    }

    private fun finishProbe(probe: ProbeConnection, message: String, color: Int) {
        if (activeProbe !== probe) return
        activeProbe = null
        connectionButtons.forEach { it.isEnabled = true }
        showStatus(message, color)
    }

    private fun showStatus(message: String, color: Int) {
        connection.text = message
        connection.compoundDrawableTintList = ColorStateList.valueOf(getColor(color))
    }

    override fun onStop() {
        val running = activeProbe
        activeProbe = null
        running?.close()
        connectionButtons.forEach { it.isEnabled = true }
        showStatus(getString(R.string.disconnected), R.color.amber)
        super.onStop()
    }

    private fun render() {
        buttons.forEach { (pad, button) -> button.showTested(pad in tested) }
        progress.progress = tested.size
        label.text = if (tested.size == buttons.size) {
            getString(R.string.complete)
        } else {
            getString(R.string.progress, tested.size, buttons.size)
        }
        reset.isEnabled = tested.isNotEmpty()
        reset.alpha = if (reset.isEnabled) 1f else 0.5f
    }

    override fun onSaveInstanceState(outState: Bundle) {
        outState.putStringArray(STATE_PADS, tested.map { it.name }.toTypedArray())
        super.onSaveInstanceState(outState)
    }

    private companion object {
        const val STATE_PADS = "tested_pads"
    }
}
