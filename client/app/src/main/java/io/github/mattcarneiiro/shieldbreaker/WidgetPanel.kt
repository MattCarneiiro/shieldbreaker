package io.github.mattcarneiiro.shieldbreaker

import android.os.Handler
import android.content.res.ColorStateList
import android.os.Looper
import android.text.format.DateFormat
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView
import java.util.Date

/** Draws the selected page's widgets. It only reads local time and the latest live status. */
internal class WidgetPanel(
    private val container: LinearLayout,
    private val now: () -> Long = System::currentTimeMillis,
    private val onRemove: (DeckWidget) -> Unit
) {
    private val context = container.context
    private val handler = Handler(Looper.getMainLooper())
    private val rows = mutableMapOf<DeckWidget, Pair<View, TextView>>()
    private var theme = DeckTheme.ORIGINAL
    private var status = LiveStatus(context.getString(R.string.disconnected), R.color.secondary)
    private var running = false
    private val tick = object : Runnable {
        override fun run() {
            refresh(DeckWidget.CLOCK)
            schedule()
        }
    }

    fun render(widgets: List<DeckWidget>, editable: Boolean = true) {
        container.removeAllViews()
        rows.clear()
        container.visibility = if (widgets.isEmpty()) View.GONE else View.VISIBLE
        for (widget in widgets) container.addView(row(widget, editable))
        applyTheme(theme)
    }

    fun applyTheme(theme: DeckTheme) {
        this.theme = theme
        for ((widget, row) in rows) {
            val card = row.first as LinearLayout
            val wrapper = card.parent as LinearLayout
            wrapper.backgroundTintList = ColorStateList.valueOf(theme.color(context, R.color.deck_surface))
            (card.getChildAt(0) as TextView).setTextColor(theme.color(context, R.color.secondary))
            wrapper.findViewWithTag<Button>(removeTag(widget))?.setTextColor(theme.color(context, R.color.lime))
            refresh(widget)
        }
    }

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
                DateFormat.getLongDateFormat(context).format(time) to R.color.primary
            DeckWidget.CONNECTION -> status.connection to status.color
            DeckWidget.UPTIME -> when (val s = status.uptimeSeconds) {
                null -> context.getString(R.string.widget_offline) to R.color.secondary
                else -> context.getString(R.string.widget_uptime_value,
                    s / 86400, s / 3600 % 24, s / 60 % 60, s % 60) to R.color.primary
            }
        }
        value.text = text
        value.setTextColor(theme.color(context, color))
        card.contentDescription = "${context.getString(title(widget))}, $text"
    }

    private fun row(widget: DeckWidget, editable: Boolean): View {
        val dp = context.resources.displayMetrics.density
        val value = TextView(context).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 22f)
            setLineSpacing(0f, 1.1f)
        }
        val card = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            isFocusable = true
            importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_YES
            addView(TextView(context).apply {
                setText(title(widget))
                setTextColor(context.getColor(R.color.secondary))
                setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f)
                importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
            })
            value.importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
            addView(value)
        }
        val name = context.getString(title(widget))
        rows[widget] = card to value
        return LinearLayout(context).apply {
            gravity = Gravity.CENTER_VERTICAL
            setBackgroundResource(R.drawable.action_feedback)
            setPadding((12 * dp).toInt(), (8 * dp).toInt(), (4 * dp).toInt(), (8 * dp).toInt())
            layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT).apply { bottomMargin = (10 * dp).toInt() }
            addView(card, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
            if (editable) addView(Button(context, null, android.R.attr.borderlessButtonStyle).apply {
                tag = removeTag(widget)
                setText(R.string.remove_button)
                isAllCaps = false
                minHeight = (48 * dp).toInt()
                setTextColor(context.getColor(R.color.lime))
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
    }
}
