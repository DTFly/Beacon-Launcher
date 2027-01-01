package dev.beacon.launcher.infrastructure.download

import java.nio.ByteBuffer
import java.nio.channels.FileChannel
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.StandardOpenOption
import java.util.concurrent.ExecutionException
import java.util.concurrent.ExecutorService
import java.util.concurrent.Future
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException
import kotlin.math.ceil

internal class RangeFileDownloader(
    private val options: DownloadEngineOptions,
    private val http: DownloadHttpClient,
    private val health: EndpointHealthRegistry,
    private val rangeSupport: RangeSupportCache,
    private val connectionExecutor: ExecutorService,
) {
    fun tryDownload(
        request: DownloadRequest,
        isCancelled: () -> Boolean,
    ): Long? {
        val totalSize = request.size ?: return null
        if (!request.allowParallelRanges || totalSize < options.rangeThresholdBytes) return null
        checkCancelled(isCancelled)

        val rangeSources = findRangeSources(request, isCancelled)
        if (rangeSources.isEmpty()) return null
        val healthyRangeSources = health.order(rangeSources, totalSize)
        val segmentCount = ceil(totalSize.toDouble() / options.rangeChunkBytes.toDouble())
            .toInt()
            .coerceIn(2, options.maxRangeConnectionsPerFile)
        val segments = buildSegments(totalSize, segmentCount)
        val attempts = mutableListOf<SegmentAttempt>()
        var assembled: Path? = null
        try {
            segments.forEachIndexed { index, segment ->
                checkCancelled(isCancelled)
                val temporary = AtomicFileMover.temporaryPart(request.destination, "segment-$index")
                val preferredSources = rotate(healthyRangeSources, index)
                val future = connectionExecutor.submit<SegmentResult> {
                    downloadSegment(
                        request = request,
                        sources = preferredSources,
                        start = segment.start,
                        end = segment.end,
                        temporary = temporary,
                        isCancelled = isCancelled,
                    )
                }
                attempts += SegmentAttempt(future, temporary)
            }

            val completed = mutableListOf<Path>()
            for (attempt in attempts) {
                val result = attempt.future.awaitSegment(isCancelled)
                if (!result.succeeded) {
                    cancelAll(attempts)
                    return null
                }
                completed.add(result.temporary!!)
            }

            assembled = AtomicFileMover.temporaryPart(request.destination, "assembled")
            assemble(completed, assembled)
            FileIntegrityVerifier.verifyDownloadedFile(assembled, request)
            AtomicFileMover.moveIntoPlace(assembled, request.destination)
            return totalSize
        } catch (cause: DownloadCancelledException) {
            throw cause
        } catch (_: DownloadException) {
            return null
        } finally {
            cancelAll(attempts)
            attempts.forEach { attempt ->
                deleteFileQuietly(attempt.temporary)
            }
            assembled?.let(::deleteFileQuietly)
        }
    }

    private fun findRangeSources(
        request: DownloadRequest,
        isCancelled: () -> Boolean,
    ): List<String> {
        val supported = mutableListOf<String>()
        val ordered = health.order(request.sources, request.size)
        for (source in ordered) {
            checkCancelled(isCancelled)
            when (rangeSupport.get(source)) {
                RangeSupportCache.State.SUPPORTED -> supported += source
                RangeSupportCache.State.UNSUPPORTED -> Unit
                null -> {
                    val probe = http.probeRange(source, isCancelled)
                    when (probe.supported) {
                        true -> {
                            rangeSupport.put(source, RangeSupportCache.State.SUPPORTED)
                            health.observeSuccess(source, probe.elapsedNanos, 1L)
                            supported += source
                        }

                        false -> {
                            rangeSupport.put(source, RangeSupportCache.State.UNSUPPORTED)
                        }

                        null -> {
                            if (probe.failure is DownloadCancelledException && isCancelled()) {
                                throw DownloadCancelledException()
                            }
                            health.observeFailure(
                                source,
                                probe.statusCode,
                                probe.retryAfterMillis,
                            )
                        }
                    }
                }
            }
        }
        return supported
    }

    private fun downloadSegment(
        request: DownloadRequest,
        sources: List<String>,
        start: Long,
        end: Long,
        temporary: Path,
        isCancelled: () -> Boolean,
    ): SegmentResult {
        var lastFailure: Throwable? = null
        val unavailable = mutableSetOf<String>()
        for (round in 0 until options.maxAttempts) {
            checkCancelled(isCancelled)
            val candidates = sources.filterNot(unavailable::contains)
            if (candidates.isEmpty()) break
            for (source in candidates) {
                checkCancelled(isCancelled)
                val outcome = http.downloadRange(source, temporary, start, end, isCancelled)
                if (outcome.succeeded) {
                    health.observeSuccess(outcome.source, outcome.elapsedNanos, outcome.bytes)
                    return SegmentResult(temporary = outcome.temporary, bytes = outcome.bytes)
                }
                health.observeFailure(source, outcome.statusCode, outcome.retryAfterMillis)
                lastFailure = outcome.failure ?: lastFailure
                if (outcome.rangeUnsupported) {
                    rangeSupport.put(source, RangeSupportCache.State.UNSUPPORTED)
                    unavailable += source
                } else if (outcome.permanentFailure) {
                    unavailable += source
                }
            }
            if (round < options.maxAttempts - 1) {
                val waitMillis = 250L * (round + 1)
                val deadline = System.nanoTime() + waitMillis * 1_000_000L
                while (System.nanoTime() < deadline) {
                    checkCancelled(isCancelled)
                    try {
                        Thread.sleep(25L)
                    } catch (_: InterruptedException) {
                        Thread.currentThread().interrupt()
                        throw DownloadCancelledException()
                    }
                }
            }
        }
        return SegmentResult(failure = lastFailure)
    }

    private fun assemble(parts: List<Path>, destination: Path) {
        FileChannel.open(
            destination,
            StandardOpenOption.CREATE,
            StandardOpenOption.WRITE,
            StandardOpenOption.TRUNCATE_EXISTING,
        ).use { output ->
            for (part in parts) {
                FileChannel.open(part, StandardOpenOption.READ).use { input ->
                    var position = 0L
                    while (position < input.size()) {
                        val written = input.transferTo(position, input.size() - position, output)
                        if (written > 0L) {
                            position += written
                        } else {
                            val buffer = ByteBuffer.allocate(256 * 1024)
                            input.position(position)
                            val read = input.read(buffer)
                            if (read < 0) break
                            buffer.flip()
                            while (buffer.hasRemaining()) output.write(buffer)
                            position += read
                        }
                    }
                }
            }
            output.force(false)
        }
    }

    private fun Future<SegmentResult>.awaitSegment(isCancelled: () -> Boolean): SegmentResult {
        while (true) {
            checkCancelled(isCancelled)
            try {
                return get(100L, TimeUnit.MILLISECONDS)
            } catch (_: TimeoutException) {
                continue
            } catch (cause: ExecutionException) {
                val actual = cause.cause
                if (actual is DownloadCancelledException && isCancelled()) throw actual
                return SegmentResult(failure = actual ?: cause)
            } catch (_: InterruptedException) {
                Thread.currentThread().interrupt()
                throw DownloadCancelledException()
            }
        }
    }

    private fun cancelAll(attempts: List<SegmentAttempt>) {
        attempts.forEach { it.future.cancel(true) }
        attempts.forEach { attempt ->
            attempt.future.awaitQuietly(2)
        }
    }

    private fun buildSegments(totalSize: Long, count: Int): List<ByteSegment> {
        val baseSize = totalSize / count
        val remainder = totalSize % count
        var cursor = 0L
        return (0 until count).map { index ->
            val length = baseSize + if (index < remainder) 1L else 0L
            val segment = ByteSegment(cursor, cursor + length - 1L)
            cursor += length
            segment
        }
    }

    private fun rotate(sources: List<String>, offset: Int): List<String> {
        if (sources.isEmpty()) return sources
        val safeOffset = offset % sources.size
        return sources.drop(safeOffset) + sources.take(safeOffset)
    }

    private fun checkCancelled(isCancelled: () -> Boolean) {
        if (isCancelled() || Thread.currentThread().isInterrupted) {
            throw DownloadCancelledException()
        }
    }

    private data class ByteSegment(val start: Long, val end: Long)

    private data class SegmentAttempt(
        val future: Future<SegmentResult>,
        val temporary: Path,
    )

    private data class SegmentResult(
        val temporary: Path? = null,
        val bytes: Long = 0L,
        val failure: Throwable? = null,
    ) {
        val succeeded: Boolean get() = temporary != null && failure == null
    }
}
