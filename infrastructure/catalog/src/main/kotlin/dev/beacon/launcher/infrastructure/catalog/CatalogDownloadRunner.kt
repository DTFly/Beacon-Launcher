package dev.beacon.launcher.infrastructure.catalog

import dev.beacon.launcher.core.model.catalog.CatalogDownloadPhase
import dev.beacon.launcher.core.model.catalog.CatalogDownloadProgress
import dev.beacon.launcher.core.model.catalog.CatalogException
import dev.beacon.launcher.infrastructure.download.DownloadCancellation
import dev.beacon.launcher.infrastructure.download.DownloadCancelledException
import dev.beacon.launcher.infrastructure.download.DownloadException
import dev.beacon.launcher.infrastructure.download.DownloadProgress
import dev.beacon.launcher.infrastructure.download.DownloadRequest
import dev.beacon.launcher.infrastructure.download.DownloadSummary
import dev.beacon.launcher.infrastructure.download.FileDownloadEngine
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

internal suspend fun FileDownloadEngine.downloadCatalog(
    requests: List<DownloadRequest>,
    onProgress: (CatalogDownloadProgress) -> Unit,
): DownloadSummary {
    if (requests.isEmpty()) {
        return DownloadSummary(
            totalFiles = 0,
            downloadedFiles = 0,
            skippedFiles = 0,
            downloadedBytes = 0L,
            elapsedMillis = 0L,
            averageBytesPerSecond = 0L,
        )
    }
    val cancellation = DownloadCancellation()
    return coroutineScope {
        val cancellationWatcher = launch(start = CoroutineStart.UNDISPATCHED) {
            try {
                awaitCancellation()
            } finally {
                cancellation.cancel()
            }
        }
        try {
            try {
                withContext(Dispatchers.IO) {
                    downloadAll(
                        requests = requests,
                        onProgress = { progress -> onProgress(progress.toCatalogProgress()) },
                        cancellation = cancellation,
                    )
                }
            } catch (cause: DownloadCancelledException) {
                throw CancellationException("目录下载已取消", cause)
            } catch (cause: DownloadException) {
                throw CatalogException("文件下载失败：${cause.message ?: "未知错误"}", cause)
            }
        } finally {
            cancellationWatcher.cancel()
        }
    }
}

private fun DownloadProgress.toCatalogProgress() = CatalogDownloadProgress(
    phase = CatalogDownloadPhase.DOWNLOADING,
    currentItem = currentItem,
    completedFiles = completedFiles,
    totalFiles = totalFiles,
    completedBytes = completedBytes,
    totalBytes = totalBytes,
)
