package io.github.mattcarneiiro.shieldbreaker

import java.util.UUID
import java.util.concurrent.Semaphore

internal enum class InputStatus(val wire: String) {
    DONE("done"),
    /** The PC refused it, because it was for a window of ShieldBreaker itself. */
    PROTECTED("protected"),
    FAILED("failed")
}

internal enum class PointerAction(val wire: String) {
    MOVE("move"), SCROLL("scroll"), CLICK("click"), RIGHT_CLICK("rightclick"), DOWN("down"), UP("up")
}

/** The keys that the Host knows. The tablet never sends a key code. */
internal enum class PcKey(val wire: String, val label: Int, val icon: Int = 0) {
    ENTER("enter", R.string.key_enter, R.drawable.glyph_enter),
    BACKSPACE("backspace", R.string.key_backspace, R.drawable.glyph_erase),
    START("start", R.string.key_start),
    SWITCH("switch", R.string.key_switch),
    COPY("copy", R.string.key_copy),
    CUT("cut", R.string.key_cut),
    PASTE("paste", R.string.key_paste),
    UNDO("undo", R.string.key_undo),
    LEFT("left", R.string.key_left, R.drawable.glyph_arrowleft),
    UP("up", R.string.key_up, R.drawable.glyph_arrowup),
    DOWN("down", R.string.key_down, R.drawable.glyph_arrowdown),
    RIGHT("right", R.string.key_right, R.drawable.glyph_arrowright),
    ESCAPE("escape", R.string.key_escape),
    TAB("tab", R.string.key_tab),
    DELETE("delete", R.string.key_delete),
    SAVE("save", R.string.key_save)
}

internal class InputRequest private constructor(type: String, arguments: Map<String, String>, id: UUID) :
    DevRequest<InputStatus>(type, arguments, id = id) {

    override fun read(status: String, data: Map<String, Any?>?): InputStatus? =
        if (data != null) null else InputStatus.entries.find { it.wire == status }

    companion object {
        const val FARTHEST = 4096
        const val LONGEST_TEXT = 200

        fun pointer(action: PointerAction, x: Int = 0, y: Int = 0, id: UUID = UUID.randomUUID()) =
            InputRequest("input_pointer", linkedMapOf("action" to action.wire, "x" to "$x", "y" to "$y"), id)

        fun text(text: String, id: UUID = UUID.randomUUID()) = InputRequest("input_text", mapOf("text" to text), id)

        fun key(key: PcKey, id: UUID = UUID.randomUUID()) = InputRequest("input_key", mapOf("key" to key.wire), id)

        /** The beginning that fits one request. It never cuts a character in two. */
        fun chunk(text: String): String {
            if (text.length <= LONGEST_TEXT) return text
            val end = if (text[LONGEST_TEXT - 1].isHighSurrogate()) LONGEST_TEXT - 1 else LONGEST_TEXT
            return text.substring(0, end)
        }

        /** What the PC can type of a text that may come from anywhere. */
        fun clean(text: String): String = buildString {
            val lines = text.replace("\r\n", "\n").replace('\r', '\n')
            for ((index, unit) in lines.withIndex()) {
                val whole = when {
                    unit.isHighSurrogate() -> lines.getOrNull(index + 1)?.isLowSurrogate() == true
                    unit.isLowSurrogate() -> index > 0 && lines[index - 1].isHighSurrogate()
                    else -> !unit.isISOControl() || unit == '\n' || unit == '\t'
                }
                if (whole) append(unit)
            }
        }
    }
}

/** What an answer of the PC belongs to. */
internal enum class InputKind { POINTER, TEXT, KEY }

/**
 * What the user does on the mouse and keyboard screen, in order, for one socket. Movements that wait are added up, so
 * a slow PC gets longer steps and never late ones.
 */
internal class InputQueue(private val wake: Semaphore = Semaphore(0)) {
    private class Step(val kind: InputKind, val action: PointerAction? = null, var x: Int = 0, var y: Int = 0,
                       val request: InputRequest? = null)

    private val steps = ArrayDeque<Step>()

    /** Called on the main thread with every answer. */
    @Volatile var onReply: (InputKind, DevOutcome<InputStatus>) -> Unit = { _, _ -> }

    fun move(x: Int, y: Int) = slide(PointerAction.MOVE, x, y)

    /** 120 is one notch of a wheel. A positive number goes up. */
    fun scroll(amount: Int) = slide(PointerAction.SCROLL, 0, amount)

    private fun slide(action: PointerAction, x: Int, y: Int) {
        synchronized(this) {
            val last = steps.lastOrNull()
            if (last?.action == action) {
                last.x = (last.x + x).coerceIn(-InputRequest.FARTHEST, InputRequest.FARTHEST)
                last.y = (last.y + y).coerceIn(-InputRequest.FARTHEST, InputRequest.FARTHEST)
            } else if (steps.size < MAX_STEPS) steps.add(Step(InputKind.POINTER, action,
                x.coerceIn(-InputRequest.FARTHEST, InputRequest.FARTHEST),
                y.coerceIn(-InputRequest.FARTHEST, InputRequest.FARTHEST)))
        }
        wake.release()
    }

    fun press(action: PointerAction) = add(Step(InputKind.POINTER, action))
    fun key(key: PcKey) = add(Step(InputKind.KEY, request = InputRequest.key(key)))
    fun text(text: String) = add(Step(InputKind.TEXT, request = InputRequest.text(text)))

    /** A refusal ends what the user did before knowing about it. */
    @Synchronized fun clear() = steps.clear()

    // Letting go is never dropped, because the button would stay down until the PC gives up.
    private fun add(step: Step): Boolean {
        synchronized(this) {
            if (steps.size >= MAX_STEPS && step.action != PointerAction.UP) return false
            steps.add(step)
        }
        wake.release()
        return true
    }

    @get:Synchronized val isEmpty: Boolean get() = steps.isEmpty()

    @Synchronized fun take(): DevCall<InputStatus>? {
        val step = steps.removeFirstOrNull() ?: return null
        val request = step.request ?: InputRequest.pointer(step.action!!, step.x, step.y)
        return DevCall(request) { onReply(step.kind, it) }
    }

    private companion object {
        const val MAX_STEPS = 64
    }
}
