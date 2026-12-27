package io.github.mattcarneiiro.shieldbreaker

import android.app.Activity
import android.app.AlertDialog
import android.content.ActivityNotFoundException
import android.content.Intent
import android.net.Uri
import android.widget.Toast
import java.io.ByteArrayOutputStream
import java.io.FileNotFoundException
import kotlin.concurrent.thread

/** Moves the layout through files the user picks. The system picker grants access to that one file only. */
internal class LayoutTransfer(
    private val activity: Activity,
    private val current: () -> DeckLayoutFile.Content,
    private val replace: (DeckLayoutFile.Content) -> Unit
) {
    fun choose() {
        val choices = arrayOf(R.string.layout_export, R.string.layout_import)
        AlertDialog.Builder(activity).setTitle(R.string.layout_title)
            .setItems(choices.map { activity.getString(it) }.toTypedArray()) { _, index ->
                if (index == 0) chooseDestination() else chooseSource()
            }
            .setNegativeButton(android.R.string.cancel, null).show()
    }

    /** Requests are rebuilt from the current deck, so results also work after Android recreates the Activity. */
    fun onResult(request: Int, result: Int, data: Intent?) {
        val uri = data?.data
        if (result != Activity.RESULT_OK || uri == null) return
        when (request) {
            EXPORT -> write(uri)
            IMPORT -> read(uri)
        }
    }

    private fun chooseDestination() {
        // Check first so a refused export doesn't leave an empty file behind.
        if (encode() == null) return warn(R.string.layout_too_large)
        open(EXPORT, Intent(Intent.ACTION_CREATE_DOCUMENT)
            .setType("application/json")
            .putExtra(Intent.EXTRA_TITLE, FILE_NAME))
    }

    private fun chooseSource() {
        // File providers disagree on the type of .json files. The content check decides what is accepted.
        open(IMPORT, Intent(Intent.ACTION_OPEN_DOCUMENT).setType("*/*"))
    }

    private fun open(request: Int, intent: Intent) {
        try {
            activity.startActivityForResult(intent.addCategory(Intent.CATEGORY_OPENABLE), request)
        } catch (_: ActivityNotFoundException) {
            warn(R.string.layout_no_picker)
        }
    }

    private fun encode() = current().let { DeckLayoutFile.encode(it.pages, it.theme) }

    private fun write(uri: Uri) {
        val bytes = encode() ?: return warn(R.string.layout_too_large)
        work({
            val output = activity.contentResolver.openOutputStream(uri, "wt") ?: throw FileNotFoundException()
            output.use { it.write(bytes) }
        }) { saved ->
            if (saved == null) warn(R.string.layout_export_failed)
            else Toast.makeText(activity, R.string.layout_exported, Toast.LENGTH_LONG).show()
        }
    }

    private fun read(uri: Uri) {
        work({
            val input = activity.contentResolver.openInputStream(uri) ?: throw FileNotFoundException()
            input.use { stream ->
                val bytes = ByteArrayOutputStream()
                val buffer = ByteArray(8192)
                // One byte past the limit is enough for the decoder to refuse the file.
                while (bytes.size() <= DeckLayoutFile.MAX_BYTES) {
                    val count = stream.read(buffer)
                    if (count < 0) break
                    bytes.write(buffer, 0, count)
                }
                bytes.toByteArray()
            }
        }) { bytes ->
            if (bytes == null) return@work warn(R.string.layout_unreadable)
            val content = DeckLayoutFile.decode(bytes, activity.getString(R.string.page_home))
                ?: return@work warn(R.string.layout_invalid)
            confirm(content)
        }
    }

    private fun confirm(content: DeckLayoutFile.Content) {
        val pages = content.pages.pages.drop(1)
        AlertDialog.Builder(activity).setTitle(R.string.layout_replace_title)
            .setMessage(activity.getString(R.string.layout_replace_message, pages.size,
                pages.sumOf { content.pages.buttonsOn(it).size }, pages.sumOf { content.pages.widgetsOn(it).size }))
            .setNegativeButton(android.R.string.cancel, null)
            .setPositiveButton(R.string.layout_replace) { _, _ -> replace(content) }.show()
    }

    // A document provider may be slow or remote, so file access stays off the main thread.
    private fun <T : Any> work(task: () -> T, done: (T?) -> Unit) {
        thread(name = "Layout file") {
            val result = try {
                task()
            } catch (_: Exception) {
                null // Providers can throw their own runtime exceptions as well as I/O and permission errors.
            }
            activity.runOnUiThread { if (!activity.isFinishing && !activity.isDestroyed) done(result) }
        }
    }

    private fun warn(message: Int) {
        AlertDialog.Builder(activity).setMessage(message).setPositiveButton(android.R.string.ok, null).show()
    }

    companion object {
        const val EXPORT = 1
        const val IMPORT = 2
        const val FILE_NAME = "shieldbreaker-layout.json"
    }
}
