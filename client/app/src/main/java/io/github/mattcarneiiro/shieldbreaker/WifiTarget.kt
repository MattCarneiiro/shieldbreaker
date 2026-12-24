package io.github.mattcarneiiro.shieldbreaker

import java.net.InetAddress

internal object WifiTarget {
    /** Parse a dotted decimal literal without resolving names or accepting shorthand. */
    fun parse(text: String): InetAddress? {
        val parts = text.split('.')
        if (parts.size != 4) return null
        val bytes = ByteArray(4)
        for ((index, part) in parts.withIndex()) {
            val value = part.toIntOrNull() ?: return null
            if (value !in 0..255 || value.toString() != part) return null
            bytes[index] = value.toByte()
        }
        return InetAddress.getByAddress(bytes).takeIf { it.isSiteLocalAddress }
    }
}
