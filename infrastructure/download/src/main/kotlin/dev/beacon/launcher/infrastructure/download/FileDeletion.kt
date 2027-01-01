package dev.beacon.launcher.infrastructure.download

import java.io.IOException
import java.nio.file.Files
import java.nio.file.Path

internal fun deleteFileQuietly(path: Path) {
    try {
        Files.deleteIfExists(path)
    } catch (_: IOException) {
        // Temporary files are safe to remove on the next cleanup attempt.
    }
}
