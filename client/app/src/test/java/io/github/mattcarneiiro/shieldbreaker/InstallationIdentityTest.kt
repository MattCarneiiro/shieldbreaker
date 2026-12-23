package io.github.mattcarneiiro.shieldbreaker

import java.io.File
import java.io.IOException
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertThrows
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [24, 35])
class InstallationIdentityTest {
    @get:Rule val temp = TemporaryFolder()

    @Test
    fun separateInstallationsHaveDistinctStableIds() {
        val dir = temp.newFolder()
        val id = InstallationIdentity.load(dir)
        assertEquals(4, id.version())
        assertEquals(2, id.variant())
        assertEquals(id, InstallationIdentity.load(dir))
        assertNotEquals(id, InstallationIdentity.load(temp.newFolder()))
    }

    @Test
    fun refusesCorruptDataWithoutReplacingIt() {
        val dir = temp.newFolder()
        val file = File(dir, "installation-id")
        for (bad in listOf("partial", "a".repeat(37), "3fd720e6-762f-121f-a8bb-98e9601a104f")) {
            file.writeText(bad)
            assertThrows(IOException::class.java) { InstallationIdentity.load(dir) }
            assertEquals(bad, file.readText())
        }
    }
}
