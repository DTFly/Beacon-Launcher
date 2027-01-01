package dev.beacon.launcher.infrastructure.minecraft.version

import dev.beacon.launcher.core.model.version.ReleaseType
import dev.beacon.launcher.core.model.version.VersionLoader
import java.nio.file.Files
import java.nio.file.Path
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class MinecraftVersionProviderTest {
    @TempDir
    lateinit var temporaryDirectory: Path

    @Test
    fun `loaders are detected from patches and libraries instead of instance names`() = runBlocking {
        val minecraftDirectory = temporaryDirectory.resolve(".minecraft")
        writeVersion(
            minecraftDirectory,
            folder = "instance-a91",
            contents = """
                {
                  "id": "instance-a91",
                  "type": "release",
                  "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
                  "patches": [
                    { "id": "game", "version": "1.0.0" },
                    { "id": "forge", "version": "91.2.7" }
                  ],
                  "libraries": [
                    { "name": "net.minecraftforge:forgespi:9.0.1" }
                  ]
                }
            """.trimIndent(),
        )
        writeVersion(
            minecraftDirectory,
            folder = "instance-b42",
            contents = """
                {
                  "id": "instance-b42",
                  "type": "release",
                  "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
                  "patches": [
                    { "id": "game", "version": "2.0.0" },
                    { "id": "neoforge", "version": "42.3.8" }
                  ],
                  "libraries": [
                    { "name": "net.neoforged.fancymodloader:loader:4.0.45" },
                    { "name": "net.minecraftforge:srgutils:0.4.15" }
                  ]
                }
            """.trimIndent(),
        )
        writeVersion(
            minecraftDirectory,
            folder = "instance-c77",
            contents = """
                {
                  "id": "instance-c77",
                  "type": "release",
                  "mainClass": "top.outlands.foundation.boot.Foundation",
                  "patches": [
                    { "id": "game", "version": "3.0.0" },
                    { "id": "cleanroom", "version": "0.7.0-test" }
                  ]
                }
            """.trimIndent(),
        )
        writeVersion(
            minecraftDirectory,
            folder = "instance-d13",
            contents = """
                {
                  "id": "instance-d13",
                  "type": "release",
                  "mainClass": "net.fabricmc.loader.impl.launch.knot.KnotClient",
                  "libraries": [
                    { "name": "net.fabricmc:fabric-loader:0.99.1" }
                  ]
                }
            """.trimIndent(),
        )
        writeVersion(
            minecraftDirectory,
            folder = "forge-looking-name",
            contents = """
                {
                  "id": "forge-looking-name",
                  "type": "release",
                  "mainClass": "net.minecraft.client.main.Main"
                }
            """.trimIndent(),
        )

        val versions = MinecraftVersionProvider(minecraftDirectory).installedVersions()
            .associateBy { it.id.value }

        assertEquals(setOf(VersionLoader.FORGE), versions.getValue("instance-a91").loaders)
        assertEquals("91.2.7", versions.getValue("instance-a91").loaderVersion)
        assertEquals("1.0.0", versions.getValue("instance-a91").minecraftVersion)
        assertEquals(setOf(VersionLoader.NEOFORGE), versions.getValue("instance-b42").loaders)
        assertEquals("42.3.8", versions.getValue("instance-b42").loaderVersion)
        assertEquals("2.0.0", versions.getValue("instance-b42").minecraftVersion)
        assertEquals(setOf(VersionLoader.CLEANROOM), versions.getValue("instance-c77").loaders)
        assertEquals("0.7.0-test", versions.getValue("instance-c77").loaderVersion)
        assertEquals("3.0.0", versions.getValue("instance-c77").minecraftVersion)
        assertEquals(setOf(VersionLoader.FABRIC), versions.getValue("instance-d13").loaders)
        assertEquals("0.99.1", versions.getValue("instance-d13").loaderVersion)
        assertEquals(setOf(VersionLoader.VANILLA), versions.getValue("forge-looking-name").loaders)
        assertTrue(versions.values.all { it.isInstalled })
    }

    @Test
    fun `custom loader reads the real Minecraft version from game patch or parent`() = runBlocking {
        val minecraftDirectory = temporaryDirectory.resolve(".minecraft")
        writeVersion(
            minecraftDirectory,
            folder = "1.20.1",
            contents = """{ "id": "1.20.1", "type": "release", "mainClass": "net.minecraft.client.main.Main" }""",
        )
        writeVersion(
            minecraftDirectory,
            folder = "Astral Trail",
            contents = """
                {
                  "id": "Astral Trail",
                  "type": "release",
                  "inheritsFrom": "1.20.1",
                  "libraries": [{ "name": "net.neoforged:neoforge:21.1.268" }]
                }
            """.trimIndent(),
        )

        val instance = MinecraftVersionProvider(minecraftDirectory).installedVersions()
            .single { it.folderName == "Astral Trail" }

        assertEquals("1.20.1", instance.minecraftVersion)
        assertEquals(setOf(VersionLoader.NEOFORGE), instance.loaders)
        assertEquals("21.1.268", instance.loaderVersion)
    }

    @Test
    fun `modern unnumbered game version remains visible for vanilla instance`() = runBlocking {
        val minecraftDirectory = temporaryDirectory.resolve(".minecraft")
        writeVersion(
            minecraftDirectory,
            folder = "26.2",
            contents = """{ "id": "26.2", "type": "release", "mainClass": "net.minecraft.client.main.Main" }""",
        )

        val instance = MinecraftVersionProvider(minecraftDirectory).installedVersions().single()

        assertEquals("26.2", instance.minecraftVersion)
        assertEquals(setOf(VersionLoader.VANILLA), instance.loaders)
    }

    @Test
    fun `loader evidence is inherited from parent versions`() = runBlocking {
        val minecraftDirectory = temporaryDirectory.resolve(".minecraft")
        writeVersion(
            minecraftDirectory,
            folder = "parent-f0",
            contents = """
                {
                  "id": "parent-f0",
                  "type": "release",
                  "libraries": [
                    { "name": "net.neoforged:neoforge:50.2.0" }
                  ]
                }
            """.trimIndent(),
        )
        writeVersion(
            minecraftDirectory,
            folder = "opaque-child-e5",
            contents = """
                {
                  "id": "opaque-child-e5",
                  "type": "release",
                  "inheritsFrom": "parent-f0",
                  "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher"
                }
            """.trimIndent(),
        )

        val child = MinecraftVersionProvider(minecraftDirectory).installedVersions()
            .single { it.id.value == "opaque-child-e5" }

        assertEquals(setOf(VersionLoader.NEOFORGE), child.loaders)
        assertEquals("50.2.0", child.loaderVersion)
    }

    @Test
    fun `combined loader patches are preserved`() = runBlocking {
        val minecraftDirectory = temporaryDirectory.resolve(".minecraft")
        writeVersion(
            minecraftDirectory,
            folder = "instance-combo-f8",
            contents = """
                {
                  "id": "instance-combo-f8",
                  "type": "release",
                  "patches": [
                    { "id": "forge", "version": "50.1.0" },
                    { "id": "optifine", "version": "HD_U_I6" }
                  ]
                }
            """.trimIndent(),
        )

        val version = MinecraftVersionProvider(minecraftDirectory).installedVersions().single()

        assertEquals(
            listOf(VersionLoader.FORGE, VersionLoader.OPTIFINE),
            version.loaders.toList(),
        )
        assertEquals("50.1.0", version.loaderVersion)
    }

    @Test
    fun `invalid version metadata is skipped without hiding valid versions`() = runBlocking {
        val minecraftDirectory = temporaryDirectory.resolve(".minecraft")
        writeVersion(
            minecraftDirectory,
            "valid",
            """{ "id": "valid", "type": "snapshot", "mainClass": "net.minecraft.client.main.Main" }""",
        )
        writeVersion(minecraftDirectory, "broken", "{ not valid json")

        val versions = MinecraftVersionProvider(minecraftDirectory).installedVersions()

        assertEquals(listOf("valid"), versions.map { it.id.value })
        assertEquals(ReleaseType.SNAPSHOT, versions.single().releaseType)
    }

    @Test
    fun `missing directory is not created during scanning`() = runBlocking {
        val minecraftDirectory = temporaryDirectory.resolve("missing")

        val versions = MinecraftVersionProvider(minecraftDirectory).installedVersions()

        assertTrue(versions.isEmpty())
        assertFalse(Files.exists(minecraftDirectory))
    }

    @Test
    fun `installed versions use a stable name order independent of modification time`() = runBlocking {
        val minecraftDirectory = temporaryDirectory.resolve(".minecraft")
        writeVersion(
            minecraftDirectory,
            "zeta",
            """{ "id": "zeta", "name": "Beta", "type": "release" }""",
        )
        writeVersion(
            minecraftDirectory,
            "alpha",
            """{ "id": "alpha", "name": "Alpha", "type": "release" }""",
        )

        val names = MinecraftVersionProvider(minecraftDirectory).installedVersions()
            .map { it.displayName }

        assertEquals(listOf("Alpha", "Beta"), names)
    }

    private fun writeVersion(minecraftDirectory: Path, folder: String, contents: String) {
        val directory = Files.createDirectories(minecraftDirectory.resolve("versions").resolve(folder))
        Files.writeString(directory.resolve("$folder.json"), contents)
    }
}

