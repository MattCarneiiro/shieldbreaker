package io.github.mattcarneiiro.shieldbreaker

import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.AtomicFile
import java.io.File
import java.io.IOException
import java.net.Socket
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.MessageDigest
import java.security.Principal
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.Date
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocketFactory
import javax.net.ssl.X509KeyManager
import javax.net.ssl.X509TrustManager
import javax.security.auth.x500.X500Principal

internal class UsbPairing(directory: File) {
    private val clientPin = AtomicFile(File(directory, "sb-client.pin"))
    private val hostPin = File(directory, "sb-host.pin")
    private val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }

    fun prepare() {
        if (!store.containsAlias(ALIAS)) {
            if (hostPin.exists()) throw IOException("Forget the previous pairing first")
            val generator = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_RSA, "AndroidKeyStore")
            val spec = KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_SIGN)
                .setKeySize(2048)
                // API 24 TLS can pass a precomputed digest to the signing provider.
                .setDigests(KeyProperties.DIGEST_SHA256, KeyProperties.DIGEST_NONE)
                .setSignaturePaddings(KeyProperties.SIGNATURE_PADDING_RSA_PKCS1)
                .setCertificateSubject(X500Principal("CN=ShieldBreaker Client"))
                .setCertificateNotBefore(Date(System.currentTimeMillis() - 300_000L))
                .setCertificateNotAfter(Date(System.currentTimeMillis() + 730L * 86_400_000L))
                .build()
            generator.initialize(spec)
            generator.generateKeyPair()
        }
        val certificate = store.getCertificate(ALIAS) as X509Certificate
        certificate.checkValidity()
        val output = clientPin.startWrite()
        try {
            output.write(fingerprint(certificate).toByteArray(Charsets.US_ASCII))
            clientPin.finishWrite(output)
        } catch (error: IOException) {
            clientPin.failWrite(output)
            throw error
        }
    }

    fun forget() {
        if (store.containsAlias(ALIAS)) store.deleteEntry(ALIAS)
        clientPin.delete()
        if (hostPin.exists() && !hostPin.delete()) throw IOException("Failed to remove Host pin")
    }

    fun socketFactory(): SSLSocketFactory {
        if (hostPin.length() !in 64L..66L) throw IOException("Missing Host pin")
        val pin = hostPin.readText(Charsets.US_ASCII).trimEnd('\r', '\n')
        if (!validPin(pin)) throw IOException("Invalid Host pin")
        val key = store.getKey(ALIAS, null) as? java.security.PrivateKey ?: throw IOException("Missing key")
        val cert = store.getCertificate(ALIAS) as X509Certificate
        cert.checkValidity()
        val manager = object : X509KeyManager {
            override fun getClientAliases(type: String?, issuers: Array<out Principal>?) =
                if (type == "RSA") arrayOf(ALIAS) else null
            override fun chooseClientAlias(types: Array<out String>?, issuers: Array<out Principal>?, socket: Socket?) =
                if (types?.contains("RSA") == true) ALIAS else null
            override fun getCertificateChain(alias: String?) = if (alias == ALIAS) arrayOf(cert) else null
            override fun getPrivateKey(alias: String?) = if (alias == ALIAS) key else null
            override fun getServerAliases(type: String?, issuers: Array<out Principal>?) = null
            override fun chooseServerAlias(type: String?, issuers: Array<out Principal>?, socket: Socket?) = null
        }
        return SSLContext.getInstance("TLS").apply {
            init(arrayOf(manager), arrayOf(PinnedHost(pin)), null)
        }.socketFactory
    }

    companion object {
        private const val ALIAS = "shieldbreaker.usb.v1"
        /** The PC has sent its certificate, so pairing was done. */
        fun paired(directory: File) = File(directory, "sb-host.pin").exists()
        fun validPin(pin: String) = pin.matches(Regex("[0-9A-F]{64}"))
        fun fingerprint(cert: X509Certificate): String =
            MessageDigest.getInstance("SHA-256").digest(cert.encoded).joinToString("") { "%02X".format(it) }
    }
}

internal class PinnedHost(private val expected: String) : X509TrustManager {
    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        val peer = chain?.firstOrNull() ?: throw CertificateException("Missing Host certificate")
        peer.checkValidity()
        if (!UsbPairing.validPin(expected) || UsbPairing.fingerprint(peer) != expected)
            throw CertificateException("Host certificate mismatch")
    }

    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        throw CertificateException("Client only")
    }
    override fun getAcceptedIssuers() = emptyArray<X509Certificate>()
}
