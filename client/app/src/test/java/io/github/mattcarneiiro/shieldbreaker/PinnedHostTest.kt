package io.github.mattcarneiiro.shieldbreaker

import java.security.KeyStore
import java.security.cert.CertificateException
import javax.net.ssl.TrustManagerFactory
import javax.net.ssl.X509TrustManager
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class PinnedHostTest {
    @Test
    fun onlyTheExactPinnedLeafIsAccepted() {
        // Use public certificates already present in the test JVM as unrelated fixtures.
        val factory = TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm())
        factory.init(null as KeyStore?)
        val certs = factory.trustManagers.filterIsInstance<X509TrustManager>().first().acceptedIssuers
            .filter { runCatching { it.checkValidity() }.isSuccess }.distinctBy { UsbPairing.fingerprint(it) }
        val pin = UsbPairing.fingerprint(certs.first())
        assertTrue(UsbPairing.validPin(pin))
        val verifier = PinnedHost(pin)
        verifier.checkServerTrusted(arrayOf(certs.first()), "RSA")
        assertThrows(CertificateException::class.java) {
            verifier.checkServerTrusted(arrayOf(certs[1], certs.first()), "RSA")
        }
        assertThrows(CertificateException::class.java) { verifier.checkServerTrusted(emptyArray(), "RSA") }
        assertThrows(CertificateException::class.java) {
            PinnedHost("").checkServerTrusted(arrayOf(certs.first()), "RSA")
        }
        assertThrows(CertificateException::class.java) { verifier.checkClientTrusted(arrayOf(certs.first()), "RSA") }
    }
}
