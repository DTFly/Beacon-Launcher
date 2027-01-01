package dev.beacon.launcher.infrastructure.accounts

import java.util.UUID
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.condition.EnabledOnOs
import org.junit.jupiter.api.condition.OS

@EnabledOnOs(OS.WINDOWS)
class WindowsCredentialStoreTest {
    @Test
    fun `credential round trip stays outside the launcher config`() = runBlocking {
        val store = WindowsCredentialStore(
            targetPrefix = "BeaconLauncher.Test.${UUID.randomUUID()}",
        )
        val accountId = UUID.randomUUID().toString()
        val payload = "{\"refreshToken\":\"test-only-secret\"}"

        store.put(accountId, payload)
        assertEquals(payload, store.get(accountId))
        store.delete(accountId)
        assertNull(store.get(accountId))
    }
}

