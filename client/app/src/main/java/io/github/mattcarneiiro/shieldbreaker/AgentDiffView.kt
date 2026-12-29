package io.github.mattcarneiiro.shieldbreaker

import android.content.Context
import android.graphics.Typeface
import android.view.View
import android.view.ViewGroup
import android.widget.BaseAdapter
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.ListView
import android.widget.TextView
import kotlin.math.ceil

/** The content of a dialog that shows one diff: what it is, with an optional note, and the lines below. */
internal class DiffPage(context: Context, path: String, private val summary: String) {
    /** The list may shorten the path, and the first part brings the whole one. */
    var path = path
    val lines = AgentDiffView(context)
    private val density = context.resources.displayMetrics.density
    private val status = TextView(context).apply {
        setTextAppearance(android.R.style.TextAppearance_Material_Body1)
        setPadding(0, 0, 0, (8 * density).toInt())
        maxLines = 6
    }
    val view = LinearLayout(context).apply {
        orientation = LinearLayout.VERTICAL
        setPadding((24 * density).toInt(), (8 * density).toInt(), (24 * density).toInt(), (8 * density).toInt())
        // Take all the space that the dialog can get, so that nothing moves while parts arrive.
        minimumWidth = context.resources.displayMetrics.widthPixels
        minimumHeight = context.resources.displayMetrics.heightPixels
        addView(status)
        addView(lines, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
    }

    fun tell(note: Int?) {
        status.text = listOfNotNull(path, summary, note?.let(status.context::getString)).joinToString("\n")
    }
}

/**
 * Shows a diff that arrives in parts, one row per line. Only the visible rows are views, so a long diff scrolls well
 * on an old tablet. Lines don't wrap: the view scrolls sideways. Each line keeps its sign, so that color is not the
 * only clue. The colors are its own, so they read the same in every dialog theme.
 */
internal class AgentDiffView(context: Context) : HorizontalScrollView(context) {
    private val lines = mutableListOf<Row>()
    // The start of a line whose end has not arrived.
    private val rest = StringBuilder()
    private val measure = row()
    private val list = Rows(context)

    private val adapter = object : BaseAdapter() {
        override fun getCount() = lines.size
        override fun getItem(position: Int) = lines[position].text
        override fun getItemId(position: Int) = position.toLong()

        override fun getView(position: Int, convertView: View?, parent: ViewGroup): View {
            val view = convertView as? TextView ?: row()
            val line = lines[position]
            view.text = line.text
            view.setTextColor(context.getColor(when (line.sign) {
                '+' -> R.color.lime
                '-' -> R.color.amber
                '@' -> R.color.secondary
                else -> R.color.primary
            }))
            return view
        }
    }

    val isEmpty get() = lines.isEmpty()

    init {
        setBackgroundColor(context.getColor(R.color.canvas))
        isFillViewport = true
        list.divider = null
        list.adapter = adapter
        addView(list, LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.MATCH_PARENT))
    }

    /** Adds one part. A part can end in the middle of a line, unless it is the last one. */
    fun add(text: String, last: Boolean) {
        rest.append(text)
        var start = 0
        while (true) {
            val end = rest.indexOf("\n", start)
            if (end < 0) break
            line(rest.substring(start, end))
            start = end + 1
        }
        rest.delete(0, start)
        if (last && rest.isNotEmpty()) {
            line(rest.toString())
            rest.clear()
        }
        adapter.notifyDataSetChanged()
        list.requestLayout()
    }

    /** A very long line becomes several rows with the same sign, because one huge row draws badly. */
    private fun line(line: String) {
        val text = line.replace("\t", "    ")
        val sign = text.firstOrNull() ?: ' '
        var start = 0
        do {
            var end = minOf(start + ROW_CHARS, text.length)
            if (end < text.length && text[end - 1].isHighSurrogate()) end--
            val piece = text.substring(start, end)
            val shown = if (start == 0) piece else "${if (sign == '+' || sign == '-') sign else ' '}…$piece"
            lines.add(Row(sign, shown))
            list.contentWidth = maxOf(list.contentWidth,
                ceil(measure.paint.measureText(shown)).toInt() + measure.paddingLeft + measure.paddingRight)
            start = end
        } while (start < text.length)
    }

    private fun row() = TextView(context).apply {
        typeface = Typeface.MONOSPACE
        textSize = 13f
        val side = (8 * resources.displayMetrics.density).toInt()
        setPadding(side, 0, side, 0)
        setHorizontallyScrolling(true)
    }

    private data class Row(val sign: Char, val text: String)

    /** As wide as its longest row. A list would otherwise take the width of its first one. */
    private class Rows(context: Context) : ListView(context) {
        var contentWidth = 0

        override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
            val width = maxOf(MeasureSpec.getSize(widthMeasureSpec), contentWidth)
            super.onMeasure(MeasureSpec.makeMeasureSpec(width, MeasureSpec.EXACTLY), heightMeasureSpec)
        }
    }

    private companion object {
        const val ROW_CHARS = 400
    }
}
