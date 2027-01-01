package dev.beacon.launcher.infrastructure.accounts

import java.util.UUID
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNotEquals
import org.junit.jupiter.api.Test

class OfflineIdentityTest {
    @Test
    fun `offline uuid matches Minecraft standard and stays stable`() {
        val first = OfflineIdentity.uuidFor("Notch")
        val second = OfflineIdentity.uuidFor("Notch")
        val other = OfflineIdentity.uuidFor("Notch_") 

        assertEquals(UUID.fromString("b50ad385-829d-3141-a216-7e7d7539ba7f"), first)
        assertEquals(first, second)
        assertEquals(3, first.version())
        assertNotEquals(first, other)
    }
}

