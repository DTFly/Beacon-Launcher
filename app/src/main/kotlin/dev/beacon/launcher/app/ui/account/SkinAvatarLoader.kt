package dev.beacon.launcher.app.ui.account

import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.toComposeImageBitmap
import dev.beacon.launcher.infrastructure.download.DownloadEngineOptions
import dev.beacon.launcher.infrastructure.download.DownloadRequest
import dev.beacon.launcher.infrastructure.download.FileDownloadEngine
import java.nio.file.Files
import java.nio.file.Path
import java.time.Duration
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.jetbrains.skia.Image

internal suspend fun loadSkinAvatar(
    accountId: String,
    skinUrl: String,
    cacheDirectory: Path,
): ImageBitmap? = withContext(Dispatchers.IO) {
    runCatching {
        Files.createDirectories(cacheDirectory)
        val safeId = accountId.replace(Regex("[^A-Za-z0-9_-]"), "_")
        val urlHash = Integer.toHexString(skinUrl.hashCode())
        val target = cacheDirectory.resolve("$safeId-$urlHash.png")
        if (!Files.isRegularFile(target) || Files.size(target) == 0L) {
            val options = DownloadEngineOptions(
                fileConcurrency = 1,
                connectionConcurrency = 2,
                maxAttempts = 2,
                rangeThresholdBytes = Long.MAX_VALUE,
                mirrorHedgeDelayMillis = 0L,
                connectTimeout = Duration.ofSeconds(10),
                requestTimeout = Duration.ofSeconds(20),
                progressIntervalMillis = 500L,
            )
            FileDownloadEngine(options).use { engine ->
                engine.downloadAll(
                    listOf(
                        DownloadRequest(
                            destination = target,
                            sources = listOf(skinUrl),
                            label = "皮肤头像",
                            allowParallelRanges = false,
                        ),
                    ),
                )
            }
        }
        val bytes = Files.readAllBytes(target)
        Image.makeFromEncoded(bytes).toComposeImageBitmap()
    }.getOrNull()
}
