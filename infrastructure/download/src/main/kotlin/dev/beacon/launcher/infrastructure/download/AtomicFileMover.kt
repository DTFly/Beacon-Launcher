package dev.beacon.launcher.infrastructure.download

import dev.beacon.launcher.library.common.path.PathStandards
import java.nio.file.AtomicMoveNotSupportedException
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.StandardCopyOption
import java.util.UUID

internal object AtomicFileMover {
    fun temporaryPart(destination: Path, tag: String = "part"): Path {
        val normalized = PathStandards.normalize(destination)
        val parent = normalized.parent ?: throw DownloadException("下载目标没有父目录：$normalized")
        Files.createDirectories(parent)
        return parent.resolve(".${normalized.fileName}.${UUID.randomUUID()}.$tag")
    }

    fun moveIntoPlace(temporary: Path, destination: Path) {
        val normalizedDestination = PathStandards.normalize(destination)
        val parent = normalizedDestination.parent
            ?: throw DownloadException("下载目标没有父目录：$normalizedDestination")
        Files.createDirectories(parent)
        try {
            Files.move(
                temporary,
                normalizedDestination,
                StandardCopyOption.ATOMIC_MOVE,
                StandardCopyOption.REPLACE_EXISTING,
            )
        } catch (_: AtomicMoveNotSupportedException) {
            Files.move(temporary, normalizedDestination, StandardCopyOption.REPLACE_EXISTING)
        }
    }
}
