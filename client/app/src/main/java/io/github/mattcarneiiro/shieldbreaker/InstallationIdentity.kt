package io.github.mattcarneiiro.shieldbreaker

import android.util.AtomicFile
import java.io.File
import java.io.FileNotFoundException
import java.io.IOException
import java.util.UUID

/** Access from a worker thread only. An unreadable identity must not silently change. */
internal object InstallationIdentity {
    @Synchronized
    @Throws(IOException::class)
    fun load(directory: File): UUID {
        val path = File(directory, "installation-id")
        val file = AtomicFile(path)
        val text = try {
            file.openRead().use { input ->
                val bytes = ByteArray(36)
                java.io.DataInputStream(input).readFully(bytes)
                if (input.read() != -1) throw IOException("Invalid identity length")
                String(bytes, Charsets.US_ASCII)
            }
        } catch (error: FileNotFoundException) {
            if (path.exists() || !directory.isDirectory) throw error
            return create(file)
        }
        val id = try {
            UUID.fromString(text)
        } catch (_: IllegalArgumentException) {
            throw IOException("Invalid installation identity")
        }
        if (id.version() != 4 || id.variant() != 2 || id.toString() != text) {
            throw IOException("Invalid installation identity")
        }
        return id
    }

    private fun create(file: AtomicFile): UUID {
        val id = UUID.randomUUID()
        val bytes = id.toString().toByteArray(Charsets.US_ASCII)
        val output = file.startWrite()
        try {
            output.write(bytes)
            file.finishWrite(output)
        } catch (error: IOException) {
            file.failWrite(output)
            throw error
        }
        if (!file.readFully().contentEquals(bytes)) throw IOException("Identity write failed")
        return id
    }
}
