package io.github.mattcarneiiro.shieldbreaker

import android.util.AtomicFile
import java.io.File
import java.io.IOException

/**
 * The last screen that the PC sent, with the names of its programs, in a file of the app that is outside backups. A
 * content that is not valid reads as no screen.
 */
internal class ScreenStore(directory: File) {
    private val file = AtomicFile(File(directory, NAME))

    fun load(): ScreenLayout {
        val bytes = try {
            file.openRead().use { input ->
                val buffer = ByteArray(ScreenLayout.MAX_BYTES + 1)
                var size = 0
                while (size < buffer.size) {
                    val read = input.read(buffer, size, buffer.size - size)
                    if (read < 0) break
                    size += read
                }
                if (size > ScreenLayout.MAX_BYTES) return ScreenLayout()
                buffer.copyOf(size)
            }
        } catch (_: IOException) {
            return ScreenLayout()
        }
        return StrictJson.parse(bytes, ScreenLayout.DEPTH)?.let(ScreenLayout::read) ?: ScreenLayout()
    }

    fun save(layout: ScreenLayout) {
        val output = try {
            file.startWrite()
        } catch (_: IOException) {
            return
        }
        try {
            output.write(layout.json().toString().toByteArray())
            file.finishWrite(output)
        } catch (_: IOException) {
            file.failWrite(output)
        }
    }

    fun clear() = file.delete()

    companion object {
        const val NAME = "screen.json"
    }
}
