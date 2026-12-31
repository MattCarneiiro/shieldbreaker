package io.github.mattcarneiiro.shieldbreaker

import android.os.Looper
import android.view.View
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf

/** A screen that the PC put together, for the tests that need something on it. */
internal fun screenOf(vararg pieces: String, page: String = "Home") =
    ScreenLayout("0123456789abcdef", listOf(ScreenPage(page, pieces.map { ScreenPiece(it) })))

/** What the tablet got the last time, so that it is there when the app opens. */
internal fun saveScreen(layout: ScreenLayout) =
    ScreenStore(RuntimeEnvironment.getApplication().noBackupFilesDir).save(layout)

internal fun saveScreen(vararg pieces: String) = saveScreen(screenOf(*pieces))

internal fun MainActivity.piece(id: String): View = requireNotNull(screenView.view(id)) { "$id is not on the screen" }

internal fun MainActivity.tile(id: String) = piece(id) as ShardButton

internal fun MainActivity.tap(id: Int) {
    findViewById<View>(id).performClick()
    shadowOf(Looper.getMainLooper()).idle()
}

internal fun MainActivity.tap(piece: String) {
    piece(piece).performClick()
    shadowOf(Looper.getMainLooper()).idle()
}

/** What a screen reader says about a control. */
internal fun View.spoken(): String =
    (contentDescription ?: createAccessibilityNodeInfo().text).toString()

/** The next question of this type. What the other parts of the screen ask is dropped. */
internal fun SmallRequests.take(type: String): DevCall<*>? =
    generateSequence { take() }.firstOrNull { "\"type\":\"$type\"" in it.encode().decodeToString() }
