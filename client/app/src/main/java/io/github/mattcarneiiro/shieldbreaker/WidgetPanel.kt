package io.github.mattcarneiiro.shieldbreaker

import android.content.res.Configuration
import android.os.Handler
import android.os.Looper
import android.text.format.DateFormat
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.TextView
import java.util.Date

/** Draws the selected page's widgets. It only reads local time and the latest live status. */
internal class WidgetPanel(
    private val container: ViewGroup,
    private val now: () -> Long = System::currentTimeMillis,
    private val onRemove: (DeckWidget) -> Unit
) {
    private val context = container.context
    private val handler = Handler(Looper.getMainLooper())
    private val rows = mutableMapOf<DeckWidget, Pair<View, TextView>>()
    private var shown = emptyList<DeckWidget>()
    private var editable = false
    private var status = LiveStatus(context.getString(R.string.disconnected), R.color.ink_soft)
    private var running = false
    private val tick = object : Runnable {
        override fun run() {
            refresh(DeckWidget.CLOCK)
            schedule()
        }
    }

    fun render(widgets: List<DeckWidget>, editable: Boolean = true) {
        shown = widgets
        this.editable = editable
        container.removeAllViews()
        rows.clear()
        container.visibility = if (widgets.isEmpty()) View.GONE else View.VISIBLE
        (container as? ShardGrid)?.columns = widgets.size.coerceIn(1, 3)
        for (widget in widgets) container.addView(row(widget, editable))
        widgets.forEach(::refresh)
    }

    fun applyTheme() = render(shown, editable)

    fun update(next: LiveStatus) {
        status = next
        refresh(DeckWidget.CONNECTION)
        refresh(DeckWidget.UPTIME)
    }

    fun start() {
        running = true
        refresh(DeckWidget.CLOCK)
        schedule()
    }

    fun stop() {
        running = false
        handler.removeCallbacks(tick)
    }

    fun valueOf(widget: DeckWidget): CharSequence? = rows[widget]?.second?.text

    // Wake just after each minute boundary instead of polling every second.
    private fun schedule() {
        handler.removeCallbacks(tick)
        if (running) handler.postDelayed(tick, MINUTE - now() % MINUTE + 50)
    }

    private fun refresh(widget: DeckWidget) {
        val (card, value) = rows[widget] ?: return
        val time = Date(now())
        val (text, color) = when (widget) {
            DeckWidget.CLOCK -> "${DateFormat.getTimeFormat(context).format(time)}\n" +
                DateFormat.getLongDateFormat(context).format(time) to R.color.ink
            DeckWidget.CONNECTION -> status.connection to status.color
            DeckWidget.UPTIME -> when (val s = status.uptimeSeconds) {
                null -> context.getString(R.string.widget_offline) to R.color.ink_soft
                else -> context.getString(R.string.widget_uptime_value,
                    s / 86400, s / 3600 % 24, s / 60 % 60, s % 60) to R.color.ink
            }
        }
        value.text = if (widget == DeckWidget.CLOCK) twoTone(context, text) else text
        value.setTextColor(context.role(color))
        card.contentDescription = "${context.getString(title(widget))}, $text"
    }

    private fun row(widget: DeckWidget, editable: Boolean): View {
        // Three beside the controller leave little room for a long word.
        val three = shown.size > 2
        val narrow = three && context.resources.configuration.orientation == Configuration.ORIENTATION_LANDSCAPE
        val value = Look.text(context, R.color.ink, if (narrow) 15f else if (three) 17f else 20f, facet = true).apply {
            setLineSpacing(0f, 1.1f)
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
        }
        val card = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            isFocusable = true
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_YES
            addView(Look.text(context, R.color.ink_soft, 13f).apply {
                setText(title(widget))
                importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
            })
            addView(value)
        }
        val name = context.getString(title(widget))
        rows[widget] = card to value
        return ShardPanel(context).apply {
            orientation = LinearLayout.VERTICAL
            // The sides between the pieces lean, so the text stays clear of them.
            val lean = if (shown.size == 1) 0 else dp(if (narrow) 6 else 10)
            val first = widget == shown.first()
            val last = widget == shown.last()
            setPadding(dp(if (narrow) 20 else 24) + if (first) 0 else lean, dp(16),
                dp(12) + if (last) 0 else lean, dp(16))
            addView(card, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
            if (editable) addView(ShardButton(context).apply {
                tag = removeTag(widget)
                form = ShardButton.Form.CHIP
                icon = R.drawable.glyph_remove
                setText(R.string.remove_button)
                contentDescription = context.getString(R.string.remove_named_widget, name)
                setOnClickListener { onRemove(widget) }
            })
        }
    }

    companion object {
        private const val MINUTE = 60_000L

        fun removeTag(widget: DeckWidget) = "remove_${widget.id}"

        fun title(widget: DeckWidget) = when (widget) {
            DeckWidget.CLOCK -> R.string.widget_clock
            DeckWidget.CONNECTION -> R.string.widget_connection
            DeckWidget.UPTIME -> R.string.widget_uptime
        }

        fun icon(widget: DeckWidget) = when (widget) {
            DeckWidget.CLOCK -> R.drawable.glyph_clock
            DeckWidget.CONNECTION -> R.drawable.glyph_link
            DeckWidget.UPTIME -> R.drawable.glyph_pc
        }
    }
}
