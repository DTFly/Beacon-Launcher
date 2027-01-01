package dev.beacon.launcher.app.ui.pages

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class InstancePresentationTest {
    @Test
    fun `instance metadata does not repeat the instance name or duplicate values`() {
        val instance = HomeInstanceOption(
            id = "greedy",
            name = "GreedyCraft2",
            minecraftVersion = "GreedyCraft2",
            loader = "Cleanroom",
        )

        assertEquals("Cleanroom", instance.metadataLine())
    }

    @Test
    fun `instance metadata keeps distinct version and loader`() {
        val instance = HomeInstanceOption(
            id = "packs",
            name = "整合包",
            minecraftVersion = "1.20.1",
            loader = "NeoForge",
            loaderVersion = "21.1.72",
        )

        assertEquals("1.20.1 · NeoForge 21.1.72", instance.metadataLine())
    }
}
