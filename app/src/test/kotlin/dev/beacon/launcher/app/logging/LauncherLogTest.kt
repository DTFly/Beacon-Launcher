package dev.beacon.launcher.app.logging

import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.attribute.FileTime
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class LauncherLogTest {
    @TempDir
    lateinit var temporaryDirectory: Path

    @Test
    fun `log directory keeps only the configured number of newest files`() = runBlocking {
        val logDirectory = temporaryDirectory.resolve("logs")
        Files.createDirectories(logDirectory)
        repeat(7) { index ->
            val file = logDirectory.resolve("launcher-old-$index.log")
            Files.writeString(file, "old $index\n")
            Files.setLastModifiedTime(file, FileTime.fromMillis(1_000L + index))
        }
        val log = LauncherLog(
            logDirectory = logDirectory,
            sessionLabel = "launcher-new",
            maxFiles = 3,
            maxBytesPerSegment = 1024,
        )

        log.info("launcher started")

        val files = Files.list(logDirectory).use { it.toList() }
        assertEquals(3, files.size)
        assertTrue(files.any { it.fileName.toString() == "launcher-new-1.log" })
        assertTrue(files.none { it.fileName.toString() == "launcher-old-0.log" })
    }

    @Test
    fun `a large log rotates to another bounded segment`() = runBlocking {
        val logDirectory = temporaryDirectory.resolve("logs")
        val log = LauncherLog(
            logDirectory = logDirectory,
            sessionLabel = "launcher-segment",
            maxFiles = 5,
            maxBytesPerSegment = 80,
        )

        log.info("first entry " + "x".repeat(70))
        log.info("second entry")

        assertTrue(Files.isRegularFile(logDirectory.resolve("launcher-segment-2.log")))
    }
}
