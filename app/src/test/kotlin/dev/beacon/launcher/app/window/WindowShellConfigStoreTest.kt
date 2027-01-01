package dev.beacon.launcher.app.window

import dev.beacon.launcher.core.model.config.DEFAULT_WINDOW_HEIGHT
import dev.beacon.launcher.core.model.config.DEFAULT_WINDOW_WIDTH
import dev.beacon.launcher.core.model.config.GameSettings
import dev.beacon.launcher.core.model.config.LauncherConfig
import dev.beacon.launcher.core.model.config.WindowSettings
import dev.beacon.launcher.infrastructure.configuration.SplitLauncherConfigFile
import java.nio.file.Files
import java.nio.file.Path
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class WindowShellConfigStoreTest {
    @TempDir
    lateinit var temporaryDirectory: Path

    @Test
    fun `loads saved size and writes only width and height`() = runBlocking {
        val directory = temporaryDirectory.resolve("config")
        val repository = SplitLauncherConfigFile(directory)
        repository.save(
            LauncherConfig(
                game = GameSettings(memoryMegabytes = 4_096),
                window = WindowSettings(width = 1_366, height = 768),
            ),
        )
        val store = WindowShellConfigStore(repository)

        assertEquals(WindowSettings(width = 1_366, height = 768), store.loadWindowSettings())
        store.saveWindowSizeBlocking(width = 1_600, height = 900)
        store.close()

        val saved = repository.load()!!
        assertEquals(4_096, saved.game.memoryMegabytes)
        assertEquals(WindowSettings(width = 1_600, height = 900), saved.window)
        val contents = Files.readString(directory.resolve("launcher.json"))
        assertTrue(contents.contains("\"window\""))
        assertTrue(contents.contains("\"width\": 1600"))
        assertTrue(contents.contains("\"height\": 900"))
        assertFalse(contents.contains("\"position\""))
        assertFalse(contents.contains("\"x\""))
        assertFalse(contents.contains("\"y\""))
    }

    @Test
    fun `missing config uses defaults and persists size on close`() = runBlocking {
        val directory = temporaryDirectory.resolve("config")
        val repository = SplitLauncherConfigFile(directory)
        val store = WindowShellConfigStore(repository)

        assertEquals(
            WindowSettings(width = DEFAULT_WINDOW_WIDTH, height = DEFAULT_WINDOW_HEIGHT),
            store.loadWindowSettings(),
        )
        store.saveWindowSizeBlocking(width = 1_440, height = 900)
        store.close()

        assertEquals(WindowSettings(width = 1_440, height = 900), repository.load()?.window)
    }

    @Test
    fun `unreadable config falls back to default without overwriting the file`() {
        val directory = temporaryDirectory.resolve("config")
        Files.createDirectories(directory)
        val path = directory.resolve("launcher.json")
        val broken = "{ broken json"
        Files.writeString(path, broken)
        val store = WindowShellConfigStore(SplitLauncherConfigFile(directory))

        assertEquals(
            WindowSettings(width = DEFAULT_WINDOW_WIDTH, height = DEFAULT_WINDOW_HEIGHT),
            store.loadWindowSettings(),
        )
        store.saveWindowSizeBlocking(width = 1_600, height = 900)
        store.close()

        assertEquals(broken, Files.readString(path))
    }
}
