package dev.beacon.launcher.infrastructure.minecraft.directory

import java.nio.file.Files
import java.nio.file.Path
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class MinecraftDirectoryResolverTest {
    @TempDir
    lateinit var temporaryDirectory: Path

    @Test
    fun `missing current directory is created and used by default`() {
        val launcherDirectory = Files.createDirectories(temporaryDirectory.resolve("launcher"))
        val officialDirectory = Files.createDirectories(
            temporaryDirectory.resolve("roaming").resolve(".minecraft"),
        )
        val resolver = resolver(temporaryDirectory.resolve("roaming"))
        val expectedCurrent = launcherDirectory.resolve(".minecraft").toAbsolutePath().normalize()

        val location = resolver.resolve(configuredDirectory = null, launcherDirectory = launcherDirectory)

        assertEquals(expectedCurrent, location.path)
        assertEquals(MinecraftDirectorySource.CURRENT_DIRECTORY, location.source)
        assertTrue(location.exists)
        assertTrue(Files.isDirectory(expectedCurrent))
        assertEquals(officialDirectory.toAbsolutePath().normalize(), location.officialDirectory)
    }

    @Test
    fun `existing current directory is reused without choosing the official directory`() {
        val launcherDirectory = Files.createDirectories(temporaryDirectory.resolve("launcher"))
        val currentDirectory = Files.createDirectories(launcherDirectory.resolve(".minecraft"))
        Files.createDirectories(temporaryDirectory.resolve("roaming").resolve(".minecraft"))
        val resolver = resolver(temporaryDirectory.resolve("roaming"))

        val location = resolver.resolve(configuredDirectory = null, launcherDirectory = launcherDirectory)

        assertEquals(currentDirectory.toAbsolutePath().normalize(), location.path)
        assertEquals(MinecraftDirectorySource.CURRENT_DIRECTORY, location.source)
    }

    @Test
    fun `official directory is available but not selected automatically`() {
        val launcherDirectory = Files.createDirectories(temporaryDirectory.resolve("launcher"))
        val appDataDirectory = temporaryDirectory.resolve("roaming")
        val officialDirectory = Files.createDirectories(appDataDirectory.resolve(".minecraft"))
        val resolver = resolver(appDataDirectory)

        val location = resolver.resolve(configuredDirectory = null, launcherDirectory = launcherDirectory)

        assertEquals(
            launcherDirectory.resolve(".minecraft").toAbsolutePath().normalize(),
            location.path,
        )
        assertEquals(MinecraftDirectorySource.CURRENT_DIRECTORY, location.source)
        assertEquals(officialDirectory.toAbsolutePath().normalize(), location.officialDirectory)
    }

    @Test
    fun `explicitly selecting the official directory identifies its source`() {
        val launcherDirectory = Files.createDirectories(temporaryDirectory.resolve("launcher"))
        val appDataDirectory = temporaryDirectory.resolve("roaming")
        val officialDirectory = Files.createDirectories(appDataDirectory.resolve(".minecraft"))
        val resolver = resolver(appDataDirectory)

        val location = resolver.resolve(
            configuredDirectory = officialDirectory.toString(),
            launcherDirectory = launcherDirectory,
        )

        assertEquals(officialDirectory.toAbsolutePath().normalize(), location.path)
        assertEquals(MinecraftDirectorySource.OFFICIAL_DIRECTORY, location.source)
        assertFalse(Files.exists(launcherDirectory.resolve(".minecraft")))
    }

    @Test
    fun `explicit current path is still identified as current folder`() {
        val launcherDirectory = Files.createDirectories(temporaryDirectory.resolve("launcher"))
        val currentDirectory = Files.createDirectories(launcherDirectory.resolve(".minecraft"))
        val resolver = resolver(temporaryDirectory.resolve("roaming"))

        val location = resolver.resolve(currentDirectory.toString(), launcherDirectory)

        assertEquals(MinecraftDirectorySource.CURRENT_DIRECTORY, location.source)
        assertTrue(location.exists)
    }

    @Test
    fun `custom configured directory is resolved relative to launcher`() {
        val launcherDirectory = Files.createDirectories(temporaryDirectory.resolve("launcher"))
        val configuredDirectory = Files.createDirectories(launcherDirectory.resolve("custom-minecraft"))
        val resolver = resolver(temporaryDirectory.resolve("roaming"))

        val location = resolver.resolve("custom-minecraft", launcherDirectory)

        assertEquals(configuredDirectory.toAbsolutePath().normalize(), location.path)
        assertEquals(MinecraftDirectorySource.CONFIGURED_DIRECTORY, location.source)
        assertTrue(location.exists)
    }

    private fun resolver(appDataDirectory: Path) = MinecraftDirectoryResolver(
        environment = mapOf("APPDATA" to appDataDirectory.toString()),
        operatingSystem = "Windows 11",
        userHome = temporaryDirectory.resolve("home"),
    )
}

