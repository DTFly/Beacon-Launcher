package dev.beacon.launcher.infrastructure.accounts

import java.util.Base64
import kotlinx.serialization.json.JsonObject
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class MinecraftProfileTexturesTest {
    @Test
    fun `upgrades Mojang HTTP skin textures to HTTPS`() {
        val texture = Base64.getEncoder().encodeToString(
            "{\"textures\":{\"SKIN\":{\"url\":\"http://textures.minecraft.net/texture/example\"}}}"
                .toByteArray(),
        )
        val profile = authJson.parseToJsonElement(
            "{\"properties\":[{\"name\":\"textures\",\"value\":\"$texture\"}]}",
        ) as JsonObject

        assertEquals(
            "https://textures.minecraft.net/texture/example",
            extractProfileSkinUrl(profile),
        )
    }
}
