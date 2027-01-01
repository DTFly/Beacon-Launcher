package dev.beacon.launcher.infrastructure.download

import dev.beacon.launcher.library.common.path.PathStandards
import java.net.URI
import java.net.http.HttpClient
import java.util.concurrent.ExecutionException
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.Semaphore
import java.util.concurrent.ThreadFactory
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference

class FileDownloadEngine(
    private val options: DownloadEngineOptions = DownloadEngineOptions(),
) : AutoCloseable {
    private val health = EndpointHealthRegistry()
    private val rangeSupport = RangeSupportCache()
    private val connectionPermits = Semaphore(options.connectionConcurrency)
    private val activeConnections = AtomicInteger(0)
    private val fileExecutor: ExecutorService = Executors.newFixedThreadPool(
        options.fileConcurrency,
        daemonThreadFactory("beacon-download-file"),
    )
    private val connectionExecutor: ExecutorService = Executors.newFixedThreadPool(
        options.connectionConcurrency,
        daemonThreadFactory("beacon-download-http"),
    )
    private val clientExecutor: ExecutorService = Executors.newFixedThreadPool(
        (options.connectionConcurrency / 2).coerceIn(4, 32),
        daemonThreadFactory("beacon-download-client"),
    )
    private val client: HttpClient = HttpClient.newBuilder()
        .version(HttpClient.Version.HTTP_1_1)
        .connectTimeout(options.connectTimeout)
        .followRedirects(HttpClient.Redirect.NORMAL)
        .executor(clientExecutor)
        .build()
    private val http = DownloadHttpClient(
        options = options,
        client = client,
        connectionPermits = connectionPermits,
        health = health,
        activeConnections = activeConnections,
    )
    private val rangeDownloader = RangeFileDownloader(
        options = options,
        http = http,
        health = health,
        rangeSupport = rangeSupport,
        connectionExecutor = connectionExecutor,
    )
    private val singleDownloader = SingleFileDownloader(
        options = options,
        http = http,
        health = health,
        connectionExecutor = connectionExecutor,
    )

    @Volatile
    private var closed = false

    fun downloadAll(
        requests: List<DownloadRequest>,
        onProgress: (DownloadProgress) -> Unit = {},
        cancellation: DownloadCancellation = DownloadCancellation(),
    ): DownloadSummary {
        check(!closed) { "下载引擎已关闭" }
        val normalized = normalizeRequests(requests)
        val startedAt = System.nanoTime()
        val (skippedRequests, missingRequests) = normalized.partition(
            FileIntegrityVerifier::isExistingFileSatisfied,
        )
        val skipped = skippedRequests.size
        val pending = missingRequests
            .sortedWith(
                compareByDescending<DownloadRequest> { it.size ?: 0L }
                    .thenBy { it.label },
            )
        if (pending.isEmpty()) {
            return DownloadSummary(
                totalFiles = normalized.size,
                downloadedFiles = 0,
                skippedFiles = skipped,
                downloadedBytes = 0L,
                elapsedMillis = elapsedMillis(startedAt),
                averageBytesPerSecond = 0L,
            )
        }

        val internalCancellation = DownloadCancellation()
        val isCancelled = {
            cancellation.isCancelled() || internalCancellation.isCancelled() || closed
        }
        val totalBytes = pending.sumOf { it.size ?: 0L }
        val tracker = ProgressTracker(
            totalFiles = pending.size,
            totalBytes = totalBytes,
            startedAtNanos = startedAt,
            intervalMillis = options.progressIntervalMillis,
            listener = onProgress,
        )
        tracker.emit(completedFiles = 0, downloadedBytes = 0L, currentItem = pending.first().label)

        val nextIndex = AtomicInteger(0)
        val firstFailure = AtomicReference<Throwable?>(null)
        val workerCount = minOf(options.fileConcurrency, pending.size)
        val workers = (0 until workerCount).map {
            fileExecutor.submit {
                while (!isCancelled()) {
                    val index = nextIndex.getAndIncrement()
                    if (index >= pending.size) break
                    val request = pending[index]
                    try {
                        val downloadedBytes = rangeDownloader.tryDownload(request, isCancelled)
                            ?: singleDownloader.download(request, isCancelled)
                        tracker.recordFileCompleted(request, downloadedBytes)
                    } catch (_: DownloadCancelledException) {
                        break
                    } catch (cause: Throwable) {
                        if (firstFailure.compareAndSet(null, cause)) {
                            internalCancellation.cancel()
                        }
                        break
                    }
                }
            }
        }
        workers.forEach { future ->
            try {
                future.get()
            } catch (cause: ExecutionException) {
                if (firstFailure.compareAndSet(null, cause.cause ?: cause)) {
                    internalCancellation.cancel()
                }
            } catch (_: InterruptedException) {
                Thread.currentThread().interrupt()
                internalCancellation.cancel()
                throw DownloadCancelledException()
            }
        }

        if (closed || cancellation.isCancelled()) throw DownloadCancelledException()
        firstFailure.get()?.let { cause ->
            if (cause is DownloadException) throw cause
            throw DownloadException("下载任务失败", cause)
        }
        val elapsedNanos = (System.nanoTime() - startedAt).coerceAtLeast(1L)
        val downloadedBytes = tracker.downloadedBytesSnapshot
        return DownloadSummary(
            totalFiles = normalized.size,
            downloadedFiles = pending.size,
            skippedFiles = skipped,
            downloadedBytes = downloadedBytes,
            elapsedMillis = elapsedNanos / 1_000_000L,
            averageBytesPerSecond = downloadedBytes * 1_000_000_000L / elapsedNanos,
        )
    }

    override fun close() {
        if (closed) return
        closed = true
        fileExecutor.shutdownNow()
        connectionExecutor.shutdownNow()
        clientExecutor.shutdownNow()
        awaitTerminationQuietly(fileExecutor)
        awaitTerminationQuietly(connectionExecutor)
        awaitTerminationQuietly(clientExecutor)
    }

    private fun normalizeRequests(requests: List<DownloadRequest>): List<DownloadRequest> {
        val destinations = HashSet<java.nio.file.Path>()
        return requests.map { request ->
            val destination = PathStandards.normalize(request.destination)
            require(destinations.add(destination)) { "下载目标重复：$destination" }
            require(destination.fileName != null) { "下载目标不是文件路径：$destination" }
            val sources = request.sources
                .filter(::isSupportedHttpUrl)
                .distinct()
            if (sources.isEmpty()) {
                throw DownloadException("${request.label} 没有有效的 HTTP/HTTPS 下载源")
            }
            request.copy(destination = destination, sources = sources)
        }
    }

    private fun isSupportedHttpUrl(source: String): Boolean {
        val uri = runCatching { URI(source) }.getOrNull() ?: return false
        return uri.scheme.equals("http", ignoreCase = true) ||
            uri.scheme.equals("https", ignoreCase = true)
    }

    private fun elapsedMillis(startedAt: Long): Long =
        ((System.nanoTime() - startedAt).coerceAtLeast(0L)) / 1_000_000L

    private inner class ProgressTracker(
        private val totalFiles: Int,
        private val totalBytes: Long,
        private val startedAtNanos: Long,
        private val intervalMillis: Long,
        private val listener: (DownloadProgress) -> Unit,
    ) {
        private var completedFiles = 0
        private var downloadedBytes = 0L
        private var lastEmitNanos = 0L
        private var lastCurrentItem: String? = null

        @Synchronized
        fun recordFileCompleted(request: DownloadRequest, bytes: Long) {
            completedFiles++
            downloadedBytes += bytes
            lastCurrentItem = request.label
            val now = System.nanoTime()
            if (
                completedFiles == totalFiles ||
                intervalMillis == 0L ||
                now - lastEmitNanos >= intervalMillis * 1_000_000L
            ) {
                emitLocked(completedFiles, downloadedBytes, request.label, now)
            }
        }

        @Synchronized
        fun emit(completedFiles: Int, downloadedBytes: Long, currentItem: String?) {
            emitLocked(completedFiles, downloadedBytes, currentItem, System.nanoTime())
        }

        val downloadedBytesSnapshot: Long
            @Synchronized get() = downloadedBytes

        private fun emitLocked(
            completedFiles: Int,
            downloadedBytes: Long,
            currentItem: String?,
            now: Long,
        ) {
            lastEmitNanos = now
            val elapsedNanos = (now - startedAtNanos).coerceAtLeast(1L)
            listener(
                DownloadProgress(
                    completedFiles = completedFiles,
                    totalFiles = totalFiles,
                    completedBytes = downloadedBytes,
                    totalBytes = totalBytes,
                    currentItem = currentItem ?: lastCurrentItem,
                    bytesPerSecond = downloadedBytes * 1_000_000_000L / elapsedNanos,
                ),
            )
        }
    }

    private companion object {
        fun awaitTerminationQuietly(executor: ExecutorService) {
            try {
                executor.awaitTermination(2, TimeUnit.SECONDS)
            } catch (_: InterruptedException) {
                Thread.currentThread().interrupt()
            }
        }

        fun daemonThreadFactory(prefix: String): ThreadFactory {
            val index = AtomicInteger(1)
            return ThreadFactory { runnable ->
                Thread(runnable, "$prefix-${index.getAndIncrement()}").apply {
                    isDaemon = true
                }
            }
        }
    }
}
