package dev.beacon.launcher.infrastructure.configuration

import dev.beacon.launcher.core.model.account.AccountId
import dev.beacon.launcher.core.model.account.AccountSummary
import dev.beacon.launcher.core.model.account.AccountType
import dev.beacon.launcher.core.model.config.AppearanceSettings
import dev.beacon.launcher.core.model.config.CURRENT_CONFIG_SCHEMA_VERSION
import dev.beacon.launcher.core.model.config.DEFAULT_WINDOW_HEIGHT
import dev.beacon.launcher.core.model.config.DEFAULT_WINDOW_WIDTH
import dev.beacon.launcher.core.model.config.GameSettings
import dev.beacon.launcher.core.model.config.InstanceSettings
import dev.beacon.launcher.core.model.config.LauncherConfig
import dev.beacon.launcher.core.model.config.ThemeMode
import dev.beacon.launcher.core.model.config.VersionIsolationMode
import dev.beacon.launcher.core.model.config.WindowSettings
import java.nio.file.Files
import java.nio.file.Path
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class SplitLauncherConfigFileTest {
    @TempDir
    lateinit var tempDirectory: Path

    @Test
    fun `settings are split by responsibility and round trip without temporary files`() = runBlocking {
        val configDirectory = tempDirectory.resolve("config")
        val file = SplitLauncherConfigFile(configDirectory)

        assertNull(file.load())
        val config = sampleConfig()
        file.save(config)

        assertTrue(Files.isRegularFile(configDirectory.resolve("launcher.json")))
        assertTrue(Files.isRegularFile(configDirectory.resolve("accounts.json")))
        assertTrue(Files.isRegularFile(configDirectory.resolve("instances.json")))
        assertEquals(1, instanceFiles(configDirectory).size)
        assertEquals(config, file.load())
        assertTrue(Files.walk(configDirectory).use { paths ->
            paths.noneMatch { it.fileName.toString().endsWith(".tmp") }
        })
    }

    @Test
    fun `instance that uses global defaults has no dedicated config file`() = runBlocking {
        val configDirectory = tempDirectory.resolve("config")
        val file = SplitLauncherConfigFile(configDirectory)
        val defaults = InstanceSettings(memoryMegabytes = 4096, javaPath = "C:\\Java\\bin\\javaw.exe")
        val config = LauncherConfig(
            game = GameSettings(
                memoryMegabytes = defaults.memoryMegabytes,
                javaPath = defaults.javaPath,
                versionIsolation = defaults.versionIsolation,
                autoJoinServer = defaults.autoJoinServer,
                instances = mapOf("Global Instance" to defaults),
            ),
        )

        file.save(config)

        assertTrue(instanceFiles(configDirectory).isEmpty())
        assertEquals(emptyMap<String, InstanceSettings>(), file.load()?.game?.instances)
    }

    @Test
    fun `invalid split file is reported and left untouched`() {
        val configDirectory = tempDirectory.resolve("config")
        Files.createDirectories(configDirectory)
        val accounts = configDirectory.resolve("accounts.json")
        val brokenContents = "{ this is not valid json"
        Files.writeString(accounts, brokenContents)

        assertThrows(InvalidLauncherConfigException::class.java) {
            runBlocking { SplitLauncherConfigFile(configDirectory).load() }
        }

        assertEquals(brokenContents, Files.readString(accounts))
    }

    @Test
    fun `newer split schema is rejected instead of overwritten`() {
        val configDirectory = tempDirectory.resolve("config")
        Files.createDirectories(configDirectory)
        val launcher = configDirectory.resolve("launcher.json")
        Files.writeString(
            launcher,
            """{ "schemaVersion": ${DOCUMENT_SCHEMA_VERSION + 1}, "appearance": { "theme": "system" } }""",
        )

        val error = assertThrows(UnsupportedConfigSchemaException::class.java) {
            runBlocking { SplitLauncherConfigFile(configDirectory).load() }
        }

        assertEquals(DOCUMENT_SCHEMA_VERSION + 1, error.foundVersion)
    }

    @Test
    fun `legacy config is migrated into split files and removed`() = runBlocking {
        val configDirectory = tempDirectory.resolve("config")
        Files.createDirectories(configDirectory)
        val legacy = configDirectory.resolve("beacon-launcher.json")
        Files.writeString(
            legacy,
            """
            {
              "schemaVersion": 7,
              "appearance": { "theme": "dark" },
              "accounts": [
                {
                  "id": "b50ad385-829d-3141-a216-7e7d7539ba7f",
                  "displayName": "Notch",
                  "type": "offline"
                }
              ],
              "game": {
                "memoryMegabytes": 4096,
                "selectedVersionId": "Astral Trail",
                "selectedAccountId": "b50ad385-829d-3141-a216-7e7d7539ba7f",
                "instances": {
                  "Astral Trail": {
                    "memoryMegabytes": 8192,
                    "versionIsolation": "enabled"
                  }
                }
              }
            }
            """.trimIndent(),
        )

        val config = SplitLauncherConfigFile(configDirectory).load()

        assertFalse(Files.exists(legacy))
        assertTrue(Files.isRegularFile(configDirectory.resolve("launcher.json")))
        assertTrue(Files.isRegularFile(configDirectory.resolve("accounts.json")))
        assertTrue(Files.isRegularFile(configDirectory.resolve("instances.json")))
        assertEquals(1, instanceFiles(configDirectory).size)
        assertEquals(CURRENT_CONFIG_SCHEMA_VERSION, config?.schemaVersion)
        assertEquals(4096, config?.game?.memoryMegabytes)
        assertEquals("Astral Trail", config?.game?.selectedVersionId)
        assertEquals(8192, config?.game?.instances?.get("Astral Trail")?.memoryMegabytes)
        assertEquals(ThemeMode.DARK, config?.appearance?.theme)
        assertEquals(1, config?.accounts?.size)
    }

    @Test
    fun `missing or unreadable window size falls back to 1200x800`() = runBlocking {
        val configDirectory = tempDirectory.resolve("config")
        Files.createDirectories(configDirectory)
        Files.writeString(
            configDirectory.resolve("launcher.json"),
            """
            {
              "schemaVersion": 1,
              "appearance": { "theme": "system" },
              "window": { "width": "invalid", "height": 900 }
            }
            """.trimIndent(),
        )

        val config = SplitLauncherConfigFile(configDirectory).load()

        assertEquals(WindowSettings(DEFAULT_WINDOW_WIDTH, DEFAULT_WINDOW_HEIGHT), config?.window)
    }

    @Test
    fun `legacy auto isolation is migrated to enabled`() = runBlocking {
        val configDirectory = tempDirectory.resolve("config")
        Files.createDirectories(configDirectory)
        Files.writeString(
            configDirectory.resolve("beacon-launcher.json"),
            """
            {
              "schemaVersion": 4,
              "game": { "memoryMegabytes": 2048, "versionIsolation": "auto" }
            }
            """.trimIndent(),
        )

        val config = SplitLauncherConfigFile(configDirectory).load()

        assertEquals(CURRENT_CONFIG_SCHEMA_VERSION, config?.schemaVersion)
        assertEquals(VersionIsolationMode.ENABLED, config?.game?.versionIsolation)
        assertEquals(emptyMap<String, InstanceSettings>(), config?.game?.instances)
    }

    private fun sampleConfig() = LauncherConfig(
        appearance = AppearanceSettings(theme = ThemeMode.DARK),
        accounts = listOf(
            AccountSummary(
                id = AccountId("b50ad385-829d-3141-a216-7e7d7539ba7f"),
                displayName = "Notch",
                type = AccountType.OFFLINE,
                skinUrl = "https://example.invalid/account.png",
            ),
        ),
        game = GameSettings(
            gameDirectory = "D:\\Games\\Minecraft",
            knownGameDirectories = listOf("D:\\Games\\Minecraft", "D:\\Portable\\Minecraft"),
            memoryMegabytes = 4096,
            javaPath = "C:\\Java\\bin\\javaw.exe",
            versionIsolation = VersionIsolationMode.ENABLED,
            autoJoinServer = "mc.example.com:25565",
            instances = mapOf(
                "My Instance" to InstanceSettings(
                    memoryMegabytes = 6144,
                    javaPath = "D:\\Java 21",
                    versionIsolation = VersionIsolationMode.DISABLED,
                    autoJoinServer = "play.example.com:25565",
                ),
            ),
            selectedVersionId = "My Instance",
            selectedAccountId = "b50ad385-829d-3141-a216-7e7d7539ba7f",
        ),
        window = WindowSettings(width = 1_440, height = 900),
    )

    private fun instanceFiles(configDirectory: Path): List<Path> {
        val directory = configDirectory.resolve("instances")
        if (!Files.isDirectory(directory)) return emptyList()
        return Files.newDirectoryStream(directory, "*.json").use { it.toList() }
    }
}
