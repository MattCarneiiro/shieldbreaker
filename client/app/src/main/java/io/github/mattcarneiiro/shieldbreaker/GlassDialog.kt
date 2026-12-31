package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.content.Context
import android.content.DialogInterface
import android.content.res.ColorStateList
import android.graphics.Canvas
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Shader
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.InsetDrawable
import android.graphics.drawable.StateListDrawable
import android.text.SpannableString
import android.text.Spanned
import android.text.style.ForegroundColorSpan
import android.text.style.RelativeSizeSpan
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.view.inputmethod.EditorInfo
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.CheckedTextView
import android.widget.CompoundButton
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ListView
import android.widget.TextView
import android.widget.Toast

/**
 * Every dialog of the app: a raised piece of the shell with light on its upper edge, rows and buttons that answer a
 * finger at once. It stays a platform dialog, so focus, the Back key and the order of the buttons don't change.
 * No button is brighter than the others, so none is suggested. Heat means that something waits for a decision.
 */
internal class GlassDialog(context: Context, private val tone: Tone = Tone.LIVE) : AlertDialog.Builder(context,
    if (DeckTheme.current == DeckTheme.HIGH_CONTRAST) R.style.PanelTheme_Contrast else R.style.PanelTheme) {
    private var wide = false

    override fun setItems(items: Array<out CharSequence>?, listener: DialogInterface.OnClickListener?): AlertDialog.Builder =
        setAdapter(PanelRows(context, items!!.toList(), choice = false), listener)

    override fun setSingleChoiceItems(items: Array<out CharSequence>?, checkedItem: Int,
                                      listener: DialogInterface.OnClickListener?): AlertDialog.Builder =
        setSingleChoiceItems(PanelRows(context, items!!.toList(), choice = true), checkedItem, listener)

    override fun setView(view: View?): AlertDialog.Builder {
        // A view that asks for the whole screen holds text to read, such as a diff.
        wide = view != null && view.minimumWidth >= context.resources.displayMetrics.widthPixels
        return super.setView(view)
    }

    override fun show(): AlertDialog = super.show().also(::dress)

    private fun dress(dialog: AlertDialog) {
        val window = dialog.window ?: return
        val metrics = context.resources.displayMetrics
        val dp = metrics.density
        window.setBackgroundDrawable(InsetDrawable(PanelDrawable(context, tone), (10 * dp).toInt()))
        val most = if (wide) 920 * dp else 580 * dp
        window.setLayout(minOf(most, metrics.widthPixels * .96f).toInt(), WindowManager.LayoutParams.WRAP_CONTENT)
        val title = context.resources.getIdentifier("alertTitle", "id", "android")
        dialog.findViewById<TextView>(title)?.apply {
            typeface = Type.facet(context)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 21f)
            setTextColor(context.role(if (tone == Tone.HEAT) R.color.heat else R.color.ink))
            setPadding(paddingLeft, (8 * dp).toInt(), paddingRight, (8 * dp).toInt())
        }
        dialog.findViewById<TextView>(android.R.id.message)?.apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 16f)
            setTextColor(context.role(R.color.ink))
            setLineSpacing(0f, 1.15f)
            setPadding(paddingLeft, (10 * dp).toInt(), paddingRight, (10 * dp).toInt())
        }
        val buttons = listOf(DialogInterface.BUTTON_NEUTRAL, DialogInterface.BUTTON_NEGATIVE, DialogInterface.BUTTON_POSITIVE)
            .mapNotNull(dialog::getButton)
        dialog.listView?.let { list ->
            list.divider = ColorDrawable(0)
            list.dividerHeight = (3 * dp).toInt()
            list.selector = ColorDrawable(0)
            list.clipToPadding = false
            val last = if (buttons.any { it.visibility == View.VISIBLE }) 6 else 22
            list.setPadding((18 * dp).toInt(), (10 * dp).toInt(), (18 * dp).toInt(), (last * dp).toInt())
        }
        buttons.forEach { Look.button(it, tone) }
        (buttons.firstOrNull()?.parent as? LinearLayout)?.let { bar ->
            val side = (16 * dp).toInt()
            bar.setPadding(side, (6 * dp).toInt(), side, (12 * dp).toInt())
            // The three keep their places and share the width, so a long label never moves the others. They have a row
            // of their own, because the bar of the platform piles up what looks too wide to it, each time it measures.
            val row = LinearLayout(context).apply { isBaselineAligned = false }
            val narrow = metrics.widthPixels < 480 * dp
            for (i in 0 until bar.childCount) if (bar.getChildAt(i) !is Button) bar.getChildAt(i).visibility = View.GONE
            for (button in buttons) {
                bar.removeView(button)
                row.addView(button, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1f).apply {
                    setMargins((2 * dp).toInt(), 0, (2 * dp).toInt(), 0)
                })
                if (narrow) button.setPadding((6 * dp).toInt(), button.paddingTop, (6 * dp).toInt(), button.paddingBottom)
            }
            bar.addView(row, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        }
        Look.dress(window.decorView)
        // The keyboard would cover the buttons, so the panel stays above it and the key of the keyboard confirms too.
        window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        confirmFromKeyboard(window.decorView, dialog)
    }

    private fun confirmFromKeyboard(view: View, dialog: AlertDialog) {
        if (view is EditText && view.maxLines == 1) {
            view.imeOptions = EditorInfo.IME_ACTION_DONE or EditorInfo.IME_FLAG_NO_EXTRACT_UI
            view.setOnEditorActionListener { _, action, _ ->
                (action == EditorInfo.IME_ACTION_DONE).also {
                    if (it) dialog.getButton(DialogInterface.BUTTON_POSITIVE)?.performClick()
                }
            }
        } else if (view is ViewGroup) for (i in 0 until view.childCount) confirmFromKeyboard(view.getChildAt(i), dialog)
    }
}

/** The upper edge leans towards the strike and carries its light. */
private class PanelDrawable(context: Context, tone: Tone) : GlassDrawable(context, Material.SHELL, tone, .5f, { w, h, dp ->
    val radius = 5 * dp
    Shard.of(floatArrayOf(0f, 16 * dp, w * .3f, 11 * dp, w, 0f, w, h - 22 * dp, w - 14 * dp, h, 0f, h), radius)
}) {
    private val dp = context.resources.displayMetrics.density
    private val line = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 2.5f * dp
    }
    private val color = context.role(tone.role)

    override fun draw(canvas: Canvas) {
        super.draw(canvas)
        val w = bounds.width().toFloat()
        line.shader = LinearGradient(w * .3f, 0f, w, 0f, fade(color, 0f), color, Shader.TileMode.CLAMP)
        canvas.save()
        canvas.translate(bounds.left.toFloat(), bounds.top.toFloat())
        canvas.drawLine(w * .3f, 13 * dp, w - 5 * dp, 3.5f * dp, line)
        canvas.restore()
    }
}

/** The first line of an entry is its name. What follows describes it. */
private class PanelRows(context: Context, items: List<CharSequence>, private val choice: Boolean) :
    ArrayAdapter<CharSequence>(context, 0, items) {

    override fun getView(position: Int, convertView: View?, parent: ViewGroup): View {
        val row = convertView as TextView? ?: newRow()
        row.text = twoTone(context, getItem(position)!!)
        return row
    }

    override fun hasStableIds() = true

    private fun newRow(): TextView {
        val dp = context.resources.displayMetrics.density
        val row = if (choice) CheckedTextView(context).apply {
            checkMarkDrawable = StateListDrawable().apply {
                addState(intArrayOf(android.R.attr.state_checked), context.getDrawable(R.drawable.glyph_check)!!.mutate()
                    .apply { setTint(context.role(R.color.core)) })
            }
        } else TextView(context)
        return row.apply {
            background = GlassTouch(context, Material.GLASS, energy = .3f)
            typeface = Type.facet(context)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 16f)
            setTextColor(context.role(R.color.ink))
            gravity = Gravity.CENTER_VERTICAL
            minHeight = (56 * dp).toInt()
            setPadding((18 * dp).toInt(), (9 * dp).toInt(), (18 * dp).toInt(), (9 * dp).toInt())
        }
    }
}

/** The same text with a quieter second part. */
internal fun twoTone(context: Context, text: CharSequence): CharSequence {
    val end = text.indexOf('\n')
    if (end < 0) return text
    return SpannableString(text).apply {
        val flags = Spanned.SPAN_EXCLUSIVE_EXCLUSIVE
        setSpan(BodySpan, end, length, flags)
        setSpan(RelativeSizeSpan(.86f), end, length, flags)
        setSpan(ForegroundColorSpan(context.role(R.color.ink_soft)), end, length, flags)
    }
}

/** Body text inside a view with the title font. TypefaceSpan takes no Typeface object before Android 9. */
private object BodySpan : android.text.style.MetricAffectingSpan() {
    override fun updateDrawState(paint: android.text.TextPaint) = updateMeasureState(paint)
    override fun updateMeasureState(paint: android.text.TextPaint) {
        paint.typeface = Typeface.DEFAULT
    }
}

/** The look of the platform views that stay in use. */
internal object Look {
    fun button(button: Button, tone: Tone = Tone.LIVE) {
        val context = button.context
        val dp = context.resources.displayMetrics.density
        button.background = GlassTouch(context, Material.GLASS, tone, .55f) { w, h, d ->
            val lean = h * .12f
            Shard.of(floatArrayOf(lean, 2 * d, w, 2 * d, w - lean, h - 2 * d, 0f, h - 2 * d), 5 * d)
        }
        button.stateListAnimator = android.animation.AnimatorInflater.loadStateListAnimator(context, R.animator.press)
        button.typeface = Type.facet(context)
        button.isAllCaps = false
        button.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15.5f)
        button.minHeight = (52 * dp).toInt()
        button.minimumHeight = (52 * dp).toInt()
        button.gravity = Gravity.CENTER
        button.maxLines = 2
        button.setPadding((14 * dp).toInt(), (6 * dp).toInt(), (14 * dp).toInt(), (6 * dp).toInt())
        button.setTextColor(ColorStateList(arrayOf(intArrayOf(-android.R.attr.state_enabled), intArrayOf()),
            intArrayOf(context.role(R.color.ink_faint), context.role(R.color.ink))))
    }

    /** A text that keeps the role of its color, so that it follows a change of the theme. */
    fun text(context: Context, role: Int, size: Float, facet: Boolean = false) = TextView(context).apply {
        setTextSize(TypedValue.COMPLEX_UNIT_SP, size)
        if (facet) typeface = Type.facet(context)
        setTag(R.id.color_role, role)
        setTextColor(context.role(role))
    }

    /** Paints every text of a layout. The colors in the layout files are those of the first theme. */
    fun theme(view: View) {
        when (view) {
            is ShardButton -> view.applyTheme()
            is ShardPanel -> view.applyTheme()
            is ControllerView, is PadButton, is DockView -> return
            is TextView -> {
                val role = view.getTag(R.id.color_role) as Int? ?: roles.firstOrNull {
                    view.context.getColor(it) == view.currentTextColor
                } ?: return
                view.setTag(R.id.color_role, role)
                view.setTextColor(view.context.role(role))
            }
        }
        if (view is ViewGroup) for (i in 0 until view.childCount) theme(view.getChildAt(i))
    }

    private val roles = listOf(R.color.ink, R.color.ink_soft, R.color.ink_faint, R.color.light, R.color.core, R.color.heat)

    /** The line that says how something stands. */
    fun heading(text: TextView) {
        text.typeface = Type.facet(text.context)
        text.setTextSize(TypedValue.COMPLEX_UNIT_SP, 16f)
        text.setTextColor(text.context.role(R.color.ink))
    }

    /** A sunken page for text that is read and scrolled. */
    fun page(view: View) {
        view.background = GlassDrawable(view.context, Material.SUNKEN)
        view.setPadding(view.dp(12), view.dp(8), view.dp(12), view.dp(8))
    }

    fun field(input: EditText) {
        val context = input.context
        val dp = context.resources.displayMetrics.density
        input.background = GlassDrawable(context, Material.SUNKEN)
        input.setTextColor(context.role(R.color.ink))
        input.setHintTextColor(context.role(R.color.ink_faint))
        input.setTextSize(TypedValue.COMPLEX_UNIT_SP, 17f)
        input.minHeight = (54 * dp).toInt()
        input.setPadding((16 * dp).toInt(), (12 * dp).toInt(), (16 * dp).toInt(), (12 * dp).toInt())
    }

    /** Gives every field and check of a view tree the look of the app. */
    fun dress(view: View) {
        when (view) {
            is EditText -> field(view)
            is CompoundButton -> {
                view.buttonTintList = ColorStateList(arrayOf(intArrayOf(android.R.attr.state_checked), intArrayOf()),
                    intArrayOf(view.context.role(R.color.light), view.context.role(R.color.ink_soft)))
                view.setTextColor(view.context.role(R.color.ink))
                view.minHeight = view.dp(52)
                view.setTextSize(TypedValue.COMPLEX_UNIT_SP, 16f)
                // The box of a view without a margin of its own would touch the edge of the panel.
                view.setPaddingRelative(view.dp(12), 0, view.dp(12), 0)
            }
            is ListView -> Unit
            is ViewGroup -> for (i in 0 until view.childCount) dress(view.getChildAt(i))
        }
    }

    /** A short message from the app itself. Android 11 and later only let the system draw it. */
    fun toast(context: Context, text: CharSequence, length: Int = Toast.LENGTH_SHORT) {
        val toast = Toast.makeText(context, text, length)
        @Suppress("DEPRECATION")
        toast.view?.apply {
            background = GlassDrawable(context, Material.SHELL)
            findViewById<TextView>(android.R.id.message)?.apply {
                typeface = Type.facet(context)
                setTextColor(context.role(R.color.ink))
                setShadowLayer(0f, 0f, 0f, 0)
                setPadding(dp(8), dp(4), dp(8), dp(4))
            }
        }
        toast.show()
    }
}
