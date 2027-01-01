package dev.beacon.launcher.app.logging

import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.StandardOpenOption
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Writes low-frequency launcher diagnostics. Callers provide the owning coroutine. */
class LauncherLog(
    private val logDirectory: Path,
    private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
    sessionLabel: String = defaultSessionLabel(),
    private val maxFiles: Int = DEFAULT_MAX_FILES,
    private val maxBytesPerSegment: Int = DEFAULT_MAX_BYTES_PER_SEGMENT,
) {
    private val sessionLabel = if (sessionLabel.startsWith("launcher-")) sessionLabel else "launcher-$sessionLabel"
    private var segment = 1
    private val writeLock = Any()

    suspend fun info(message: String, cause: Throwable? = null) {
        append("INFO", message, cause)
    }

    suspend fun warning(message: String, cause: Throwable? = null) {
        append("WARN", message, cause)
    }

    suspend fun error(message: String, cause: Throwable? = null) {
        append("ERROR", message, cause)
    }

    private suspend fun append(level: String, message: String, cause: Throwable?) = withContext(ioDispatcher) {
        synchronized(writeLock) {
            runCatching {
                Files.createDirectories(logDirectory)
                val line = buildLine(level, message, cause)
                var target = segmentFile()
                if (Files.exists(target) && Files.size(target) + line.size > maxBytesPerSegment) {
                    segment += 1
                    target = segmentFile()
                }
                Files.write(
                    target,
                    line,
                    StandardOpenOption.CREATE,
                    StandardOpenOption.APPEND,
                )
                pruneOldFiles()
            }
        }
    }

    private fun segmentFile(): Path = logDirectory.resolve("$sessionLabel-$segment.log")

    private fun buildLine(level: String, message: String, cause: Throwable?): ByteArray {
        val timestamp = LocalDateTime.now().format(TIME_FORMAT)
        val detail = cause?.let { error ->
            val trace = error.stackTraceToString().take(MAX_CAUSE_CHARS)
            "\n$trace"
        }.orEmpty()
        return "$timestamp [$level] $message$detail\n".toByteArray(Charsets.UTF_8)
    }

    private fun pruneOldFiles() {
        if (!Files.isDirectory(logDirectory)) return
        Files.newDirectoryStream(logDirectory, "launcher-*.log").use { files ->
            val ordered = files.filter(Files::isRegularFile)
                .sortedWith(compareBy<Path>({ Files.getLastModifiedTime(it).toMillis() }, { it.fileName.toString() }))
            ordered.dropLast(maxFiles.coerceAtLeast(1)).forEach { old ->
                Files.deleteIfExists(old)
            }
        }
    }

    internal companion object {
        internal const val DEFAULT_MAX_FILES = 5
        internal const val DEFAULT_MAX_BYTES_PER_SEGMENT = 2 * 1024 * 1024
        private const val MAX_CAUSE_CHARS = 4_096
        private val TIME_FORMAT = DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss")

        private fun defaultSessionLabel(): String {
            val timestamp = LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss"))
            return "launcher-$timestamp-${ProcessHandle.current().pid()}"
        }
    }
}
