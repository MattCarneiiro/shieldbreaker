package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.app.AlertDialog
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
    private lateinit var usbButtons: List<Button>
    private var activeProbe: UsbProbe? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)

        connection = findViewById(R.id.connection)
        usbButtons = listOf(R.id.test_usb, R.id.identify, R.id.pair, R.id.verify).map { findViewById(it) }
        findViewById<Button>(R.id.test_usb).setOnClickListener { checkUsb(Action.HELLO) }
        findViewById<Button>(R.id.identify).setOnClickListener { checkUsb(Action.IDENTIFY) }
        findViewById<Button>(R.id.verify).setOnClickListener { checkUsb(Action.VERIFY) }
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

    private enum class Action { HELLO, IDENTIFY, PREPARE, VERIFY, FORGET }

    private fun pairingDialog() {
        AlertDialog.Builder(this)
            .setTitle(R.string.pair)
            .setMessage(R.string.pair_info)
            .setPositiveButton(R.string.prepare) { _, _ -> checkUsb(Action.PREPARE) }
            .setNegativeButton(android.R.string.cancel, null)
            .setNeutralButton(R.string.forget) { _, _ ->
                AlertDialog.Builder(this)
                    .setMessage(R.string.confirm_forget)
                    .setPositiveButton(R.string.forget) { _, _ -> checkUsb(Action.FORGET) }
                    .setNegativeButton(android.R.string.cancel, null).show()
            }.show()
    }

    private fun checkUsb(action: Action) {
        if (activeProbe != null) return
        val probe = UsbProbe()
        activeProbe = probe
        usbButtons.forEach { it.isEnabled = false }
        showStatus(getString(R.string.checking), R.color.secondary)
        thread(name = "USB probe") {
            val message = try {
                probe.use { perform(action, it) }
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
                else -> R.string.pairing_error
            }
            runOnUiThread {
                finishProbe(probe, message ?: getString(error), if (message == null) R.color.amber else R.color.lime)
            }
        }
    }

    private fun perform(action: Action, probe: UsbProbe): String? = when (action) {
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

    private fun finishProbe(probe: UsbProbe, message: String, color: Int) {
        if (activeProbe !== probe) return
        activeProbe = null
        usbButtons.forEach { it.isEnabled = true }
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
        usbButtons.forEach { it.isEnabled = true }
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
