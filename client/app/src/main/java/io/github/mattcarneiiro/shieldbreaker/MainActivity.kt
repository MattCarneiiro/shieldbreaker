package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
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
    private lateinit var testUsb: Button
    private var activeProbe: UsbProbe? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)

        connection = findViewById(R.id.connection)
        testUsb = findViewById(R.id.test_usb)
        testUsb.setOnClickListener { checkUsb() }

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

    private fun checkUsb() {
        if (activeProbe != null) return
        val probe = UsbProbe()
        activeProbe = probe
        testUsb.isEnabled = false
        showStatus(R.string.checking, R.color.secondary)
        thread(name = "USB probe") {
            val success = probe.check()
            runOnUiThread {
                if (activeProbe !== probe) return@runOnUiThread
                activeProbe = null
                testUsb.isEnabled = true
                if (success) showStatus(R.string.passed, R.color.lime)
                else showStatus(R.string.failed, R.color.amber)
            }
        }
    }

    private fun showStatus(message: Int, color: Int) {
        connection.setText(message)
        connection.compoundDrawableTintList = ColorStateList.valueOf(getColor(color))
    }

    override fun onStop() {
        val running = activeProbe
        activeProbe = null
        running?.close()
        testUsb.isEnabled = true
        showStatus(R.string.disconnected, R.color.amber)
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
