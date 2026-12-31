package io.github.mattcarneiiro.shieldbreaker

import java.io.Closeable
import java.net.ProtocolException
import java.util.concurrent.Semaphore
import java.util.concurrent.TimeUnit

internal enum class ActionFeedbackKind(val wireName: String) {
    COUNTER("counter"), SHORTCUT("shortcut"), LAUNCH("launch"), SCRIPT("script"), MACRO("macro"), MEDIA("media"), PC("pc")
}

internal enum class RemoteAction(
    val id: String,
    val feedbackKind: ActionFeedbackKind,
    val optionLabel: Int,
    val feedbackLabel: Int = optionLabel
) {
    INCREMENT("counter.increment", ActionFeedbackKind.COUNTER, R.string.increment_pc, R.string.pc_add),
    RESET("counter.reset", ActionFeedbackKind.COUNTER, R.string.reset_pc_counter, R.string.pc_reset),
    SELECT_ALL("keyboard.selectall", ActionFeedbackKind.SHORTCUT, R.string.shortcut_select_all),
    FIND("keyboard.find", ActionFeedbackKind.SHORTCUT, R.string.shortcut_find),
    OPEN_NOTEPAD("app.notepad", ActionFeedbackKind.LAUNCH, R.string.app_open_notepad, R.string.app_notepad),
    OPEN_CALCULATOR("app.calculator", ActionFeedbackKind.LAUNCH, R.string.app_open_calculator, R.string.app_calculator),
    // Fixed keys. The tablet never sends a key code or a volume level.
    MEDIA_PLAY_PAUSE("media.playpause", ActionFeedbackKind.MEDIA, R.string.media_play_pause),
    MEDIA_NEXT("media.next", ActionFeedbackKind.MEDIA, R.string.media_next),
    MEDIA_PREVIOUS("media.previous", ActionFeedbackKind.MEDIA, R.string.media_previous),
    MEDIA_MUTE("media.mute", ActionFeedbackKind.MEDIA, R.string.media_mute),
    MEDIA_VOLUME_UP("media.volumeup", ActionFeedbackKind.MEDIA, R.string.media_volume_up),
    MEDIA_VOLUME_DOWN("media.volumedown", ActionFeedbackKind.MEDIA, R.string.media_volume_down),
    // Fixed keys for the PC itself. There is no shut down and no restart.
    PC_LOCK("pc.lock", ActionFeedbackKind.PC, R.string.pc_lock),
    PC_SCREEN_OFF("pc.screenoff", ActionFeedbackKind.PC, R.string.pc_screenoff),
    PC_DESKTOP("pc.desktop", ActionFeedbackKind.PC, R.string.pc_desktop),
    PC_TASK_VIEW("pc.taskview", ActionFeedbackKind.PC, R.string.pc_taskview),
    PC_SCREENSHOT("pc.screenshot", ActionFeedbackKind.PC, R.string.pc_screenshot),
    PC_SLEEP("pc.sleep", ActionFeedbackKind.PC, R.string.pc_sleep),
    // The PC owner maps each slot to a file or folder. The tablet never sends or stores a path.
    OPEN_TARGET_1("open.slot1", ActionFeedbackKind.LAUNCH, R.string.target_open_1, R.string.target_1),
    OPEN_TARGET_2("open.slot2", ActionFeedbackKind.LAUNCH, R.string.target_open_2, R.string.target_2),
    OPEN_TARGET_3("open.slot3", ActionFeedbackKind.LAUNCH, R.string.target_open_3, R.string.target_3),
    OPEN_TARGET_4("open.slot4", ActionFeedbackKind.LAUNCH, R.string.target_open_4, R.string.target_4),
    // The PC owner pins each script by path and hash. The tablet never sends a path, arguments or script text.
    RUN_SCRIPT_1("script.slot1", ActionFeedbackKind.SCRIPT, R.string.script_run_1, R.string.script_1),
    RUN_SCRIPT_2("script.slot2", ActionFeedbackKind.SCRIPT, R.string.script_run_2, R.string.script_2),
    RUN_SCRIPT_3("script.slot3", ActionFeedbackKind.SCRIPT, R.string.script_run_3, R.string.script_3),
    RUN_SCRIPT_4("script.slot4", ActionFeedbackKind.SCRIPT, R.string.script_run_4, R.string.script_4),
    // The PC owner defines each macro's steps. The tablet never sends or stores them.
    RUN_MACRO_1("macro.slot1", ActionFeedbackKind.MACRO, R.string.macro_run_1, R.string.macro_1),
    RUN_MACRO_2("macro.slot2", ActionFeedbackKind.MACRO, R.string.macro_run_2, R.string.macro_2),
    RUN_MACRO_3("macro.slot3", ActionFeedbackKind.MACRO, R.string.macro_run_3, R.string.macro_3),
    RUN_MACRO_4("macro.slot4", ActionFeedbackKind.MACRO, R.string.macro_run_4, R.string.macro_4);

    val reportsCounter: Boolean get() = feedbackKind == ActionFeedbackKind.COUNTER
    val opensTarget: Boolean get() = id.startsWith("open.slot")
    /** A place that the PC owner fills with a file, a folder, a script or a macro. */
    val isSlot: Boolean get() = opensTarget || feedbackKind == ActionFeedbackKind.SCRIPT ||
        feedbackKind == ActionFeedbackKind.MACRO
}

internal enum class ActionStatus(val wireName: String) {
    EXECUTED("executed"), DENIED("denied"), DUPLICATE("duplicate"), LIMIT("limit"), FAILED("failed")
}

internal data class ActionFeedback(val status: ActionStatus, val counterValue: Long? = null) {
    init {
        require(counterValue == null || status == ActionStatus.EXECUTED)
    }
}

/** One socket owns this queue. A new connection never inherits work from the old one. */
internal class RemoteActions : Closeable {
    private var queued: RemoteAction? = null

    /** Ends the wait of the worker, also for other queues of the same socket. */
    val wake = Semaphore(0)
    private var busy = false
    private var closed = false

    @Synchronized
    fun submit(action: RemoteAction): Boolean {
        if (busy || closed) return false
        busy = true
        queued = action
        wake.release()
        return true
    }

    // Only the connection worker touches the stream, including during state refreshes.
    fun processNext(waitNanos: Long, exchange: (ProbeRequest) -> ProbeReply?): ActionFeedback? {
        wake.tryAcquire(waitNanos, TimeUnit.NANOSECONDS)
        wake.drainPermits()
        val action = synchronized(this) { queued.also { queued = null } } ?: return null
        val feedback = exchange(ProbeRequest(action = action))?.feedback
            ?: throw ProtocolException("Invalid action acknowledgement")
        synchronized(this) { busy = false }
        return feedback
    }

    @Synchronized
    override fun close() {
        closed = true
        queued = null
    }
}
