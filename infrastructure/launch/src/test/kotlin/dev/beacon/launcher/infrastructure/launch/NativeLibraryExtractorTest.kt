package dev.beacon.launcher.infrastructure.launch

import java.nio.file.Files
import java.nio.file.Path
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import org.junit.jupiter.api.Assertions.assertArrayEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class NativeLibraryExtractorTest {
    @TempDir
    lateinit var temporaryDirectory: Path

    @Test
    fun `nested native jar entries are flattened into root and java library path`() {
        val jar = temporaryDirectory.resolve("natives.jar")
        val dll = "lwjgl-dll".toByteArray()
        ZipOutputStream(Files.newOutputStream(jar)).use { zip ->
            zip.putNextEntry(ZipEntry("windows/x64/org/lwjgl/lwjgl.dll"))
            zip.write(dll)
            zip.closeEntry()
            zip.putNextEntry(ZipEntry("META-INF/MANIFEST.MF"))
            zip.write("ignored".toByteArray())
            zip.closeEntry()
        }
        val destination = temporaryDirectory.resolve("natives")

        NativeLibraryExtractor.extract(listOf(jar), destination, cacheKey = "test-v1")

        assertArrayEquals(dll, Files.readAllBytes(destination.resolve("lwjgl.dll")))
        assertArrayEquals(dll, Files.readAllBytes(destination.resolve("java/lwjgl.dll")))
        assertTrue(Files.isDirectory(destination.resolve("jna")))
        assertTrue(Files.isRegularFile(destination.resolve(".complete")))
        assertArrayEquals("test-v1".toByteArray(), Files.readAllBytes(destination.resolve(".complete")))
    }

    @Test
    fun `every instance uses its own natives directory named by version folder`() {
        val dataDirectory = temporaryDirectory.resolve(".bl")

        val first = NativeLibraryExtractor.instanceDirectory(dataDirectory, "Astral Trail")
        val second = NativeLibraryExtractor.instanceDirectory(dataDirectory, "GreedyCraft2")

        org.junit.jupiter.api.Assertions.assertEquals(
            dataDirectory.resolve("cache/natives/Astral Trail"),
            first,
        )
        assertTrue(first != second)
    }
}
