package io.github.mattcarneiiro.shieldbreaker

import android.content.pm.ApplicationInfo
import android.content.pm.PackageManager
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config
import java.io.File

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class SecurityAppTest {
    private val context = RuntimeEnvironment.getApplication()

    // Another app on the tablet has one way in: starting the launcher screen.
    @Test @Suppress("DEPRECATION") fun onlyTheLauncherScreenIsExported() {
        val info = context.packageManager.getPackageInfo(context.packageName, PackageManager.GET_ACTIVITIES or
            PackageManager.GET_SERVICES or PackageManager.GET_RECEIVERS or PackageManager.GET_PROVIDERS)
        val components = info.activities.orEmpty().toList() + info.services.orEmpty() +
            info.receivers.orEmpty() + info.providers.orEmpty()

        assertEquals(listOf(MainActivity::class.java.name), components.filter { it.exported }.map { it.name })
    }

    @Test fun backupAndPlaintextTrafficAreOff() {
        val flags = context.applicationInfo.flags
        assertEquals(0, flags and ApplicationInfo.FLAG_ALLOW_BACKUP)
        assertEquals(0, flags and ApplicationInfo.FLAG_USES_CLEARTEXT_TRAFFIC)
    }

    // Prompts, replies and paths reach the screen only. Gradle runs unit tests in the module folder.
    @Test fun theAppWritesNothingToTheSystemLog() {
        val sources = File("src/main/java").walk().filter { it.extension == "kt" || it.extension == "java" }.toList()
        assertTrue(sources.isNotEmpty())
        val logging = Regex("""android\.util\.Log\b|\bLog\.[vdiwe]\(|\bprintln\(|\bprintStackTrace\(|System\.(out|err)""")

        assertEquals(emptyList<String>(), sources.filter { logging.containsMatchIn(it.readText()) }.map { it.name })
    }
}
