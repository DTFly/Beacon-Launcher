package dev.beacon.launcher.app.startup

import java.util.UUID
import org.junit.jupiter.api.Assertions.assertNotNull
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assumptions.assumeTrue
import org.junit.jupiter.api.Test

class WindowsSingleInstanceGuardTest {
    @Test
    fun `second acquisition is rejected until the first guard closes`() {
        assumeTrue(System.getProperty("os.name").startsWith("Windows", ignoreCase = true))
        val mutexName = "Local\\BeaconLauncher.Test.${ProcessHandle.current().pid()}.${UUID.randomUUID()}"

        val first = WindowsSingleInstanceGuard.tryAcquire(mutexName)
        assertNotNull(first)
        assertNull(WindowsSingleInstanceGuard.tryAcquire(mutexName))

        first!!.close()

        WindowsSingleInstanceGuard.tryAcquire(mutexName).use { replacement ->
            assertNotNull(replacement)
        }
    }
}
