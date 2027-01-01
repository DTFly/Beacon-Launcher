package dev.beacon.launcher.app.startup

import java.nio.file.Path
import java.util.Properties
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class StartupOptionsResolverTest {
    private val workingDirectory = Path.of("D:/Portable").toAbsolutePath()

    @Test
    fun `explicit config argument has highest priority`() {
        val properties = Properties().apply {
            setProperty("beacon.config", "property.json")
        }
        val options = StartupOptionsResolver.resolve(
            args = arrayOf("--config-dir", "custom-config"),
            environment = mapOf("BEACON_CONFIG_FILE" to "environment.json"),
            properties = properties,
            workingDirectory = workingDirectory,
        )

        assertEquals(workingDirectory.resolve("custom-config"), options.configDirectory)
    }

    @Test
    fun `missing arguments fall back to the working directory`() {
        val options = StartupOptionsResolver.resolve(
            args = emptyArray(),
            environment = emptyMap(),
            properties = Properties(),
            workingDirectory = workingDirectory,
        )

        assertEquals(
            workingDirectory.resolve(".bl/config"),
            options.configDirectory,
        )
        assertEquals(workingDirectory.resolve(".bl"), options.dataDirectory)
        assertEquals(workingDirectory, options.launcherDirectory)
    }

    @Test
    fun `launcher directory and config are passed explicitly by compact bootstrap`() {
        val launcherDirectory = Path.of("D:/Portable").toAbsolutePath()
        val config = launcherDirectory.resolve(".bl/config")

        val options = StartupOptionsResolver.resolve(
            args = arrayOf("--launcher-dir", launcherDirectory.toString(), "--config-dir", config.toString()),
            environment = emptyMap(),
            properties = Properties(),
            workingDirectory = Path.of("C:/Windows").toAbsolutePath(),
        )

        assertEquals(launcherDirectory, options.launcherDirectory)
        assertEquals(config, options.configDirectory)
    }
}

