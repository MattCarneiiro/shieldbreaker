package io.github.mattcarneiiro.shieldbreaker

import android.app.AlertDialog
import android.os.Looper
import android.view.View
import android.view.ViewGroup
import org.robolectric.Shadows.shadowOf
import org.robolectric.shadows.ShadowAlertDialog

/** The steps that a user takes to change a page, for the tests that need a page with something on it. */
internal val MainActivity.tiles: ViewGroup get() = findViewById(R.id.custom_controls)

internal val MainActivity.cards: ViewGroup get() = findViewById(R.id.widget_controls)

internal fun MainActivity.tap(id: Int) {
    findViewById<View>(id).performClick()
    shadowOf(Looper.getMainLooper()).idle()
}

/** Taps a piece of the catalogue and goes back to the page. */
internal fun MainActivity.pick(piece: Any) {
    tap(R.id.place_add)
    check(findViewById<View>(R.id.catalogue).findViewWithTag<View>(piece).performClick())
    shadowOf(Looper.getMainLooper()).idle()
    tap(R.id.place_home)
}

internal fun MainActivity.editTile(index: Int): AlertDialog {
    check(tiles.findViewWithTag<View>("button_$index").performLongClick())
    shadowOf(Looper.getMainLooper()).idle()
    return ShadowAlertDialog.getLatestAlertDialog()
}

/** A new button with its editor open. */
internal fun MainActivity.newButton(): AlertDialog {
    pick(RemoteAction.OPEN_NOTEPAD)
    return editTile(tiles.childCount - 1)
}

/** What a screen reader says about a control. */
internal fun View.spoken(): String =
    (contentDescription ?: createAccessibilityNodeInfo().text).toString()

/** The next question of this type. What the other parts of the screen ask is dropped. */
internal fun SmallRequests.take(type: String): DevCall<*>? =
    generateSequence { take() }.firstOrNull { "\"type\":\"$type\"" in it.encode().decodeToString() }
