package dev.beacon.launcher.infrastructure.download

import java.io.IOException
import java.net.URI
import java.net.http.HttpClient
import java.net.http.HttpRequest
import java.net.http.HttpResponse
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.StandardOpenOption
import java.time.ZonedDateTime
import java.time.format.DateTimeFormatter
import java.util.concurrent.ExecutionException
import java.util.concurrent.Semaphore
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException
import java.util.concurrent.atomic.AtomicInteger

internal data class AttemptResult(
    val source: String,
    val temporary: Path? = null,
    val statusCode: Int? = null,
    val failure: Throwable? = null,
    val bytes: Long = 0L,
    val elapsedNanos: Long = 0L,
    val retryAfterMillis: Long? = null,
    val rangeUnsupported: Boolean = false,
    val permanentFailure: Boolean = false,
) {
    val succeeded: Boolean get() = failure == null && temporary != null
}

internal data class RangeProbeResult(
    val source: String,
    val supported: Boolean? = null,
    val statusCode: Int? = null,
    val failure: Throwable? = null,
    val elapsedNanos: Long = 0L,
    val retryAfterMillis: Long? = null,
)

internal class DownloadHttpClient(
    private val options: DownloadEngineOptions,
    private val client: HttpClient,
    private val connectionPermits: Semaphore,
    private val health: EndpointHealthRegistry,
    private val activeConnections: AtomicInteger,
) {
    fun downloadSingle(
        request: DownloadRequest,
        source: String,
        temporary: Path,
        isCancelled: () -> Boolean,
    ): AttemptResult {
        val startedAt = System.nanoTime()
        return try {
            when (val responseResult = sendFile(
                source = source,
                temporary = temporary,
                range = null,
                expectedBytes = request.size,
                isCancelled = isCancelled,
            )) {
                is FileSendResult.Failed -> responseResult.result
                is FileSendResult.Received -> {
                    val response = responseResult.response
                    if (response.statusCode() in 200..299) {
                        AttemptResult(
                            source = source,
                            temporary = temporary,
                            statusCode = response.statusCode(),
                            bytes = Files.size(temporary),
                            elapsedNanos = System.nanoTime() - startedAt,
                        )
                    } else {
                        deleteFileQuietly(temporary)
                        AttemptResult(
                            source = source,
                            statusCode = response.statusCode(),
                            failure = IOException("HTTP ${response.statusCode()}"),
                            elapsedNanos = System.nanoTime() - startedAt,
                            retryAfterMillis = parseRetryAfterMillis(response),
                            permanentFailure = isPermanentHttpFailure(response.statusCode()),
                        )
                    }
                }
            }
        } catch (cause: Exception) {
            deleteFileQuietly(temporary)
            AttemptResult(
                source = source,
                failure = cause,
                elapsedNanos = System.nanoTime() - startedAt,
            )
        }
    }

    fun downloadRange(
        source: String,
        temporary: Path,
        start: Long,
        end: Long,
        isCancelled: () -> Boolean,
    ): AttemptResult {
        val startedAt = System.nanoTime()
        return try {
            when (val responseResult = sendFile(
                source = source,
                temporary = temporary,
                range = ByteRange(start, end),
                expectedBytes = end - start + 1L,
                isCancelled = isCancelled,
            )) {
                is FileSendResult.Failed -> responseResult.result
                is FileSendResult.Received -> {
                    val response = responseResult.response
                    val status = response.statusCode()
                    when {
                        status == HttpURLConnectionCodes.PARTIAL_CONTENT &&
                            contentRangeMatches(response, start, end) -> {
                            val expectedLength = end - start + 1L
                            val actualLength = Files.size(temporary)
                            if (actualLength != expectedLength) {
                                deleteFileQuietly(temporary)
                                AttemptResult(
                                    source = source,
                                    statusCode = status,
                                    failure = IOException(
                                        "分片大小不匹配（期望 $expectedLength，实际 $actualLength）",
                                    ),
                                    elapsedNanos = System.nanoTime() - startedAt,
                                )
                            } else {
                                AttemptResult(
                                    source = source,
                                    temporary = temporary,
                                    statusCode = status,
                                    bytes = actualLength,
                                    elapsedNanos = System.nanoTime() - startedAt,
                                )
                            }
                        }

                        status == 200 -> {
                            deleteFileQuietly(temporary)
                            AttemptResult(
                                source = source,
                                statusCode = status,
                                failure = IOException("服务器不支持分段下载"),
                                elapsedNanos = System.nanoTime() - startedAt,
                                rangeUnsupported = true,
                            )
                        }

                        else -> {
                            deleteFileQuietly(temporary)
                            AttemptResult(
                                source = source,
                                statusCode = status,
                                failure = IOException("HTTP $status"),
                                elapsedNanos = System.nanoTime() - startedAt,
                                retryAfterMillis = parseRetryAfterMillis(response),
                                rangeUnsupported = status == 416,
                                permanentFailure = isPermanentHttpFailure(status),
                            )
                        }
                    }
                }
            }
        } catch (cause: Exception) {
            deleteFileQuietly(temporary)
            AttemptResult(
                source = source,
                failure = cause,
                elapsedNanos = System.nanoTime() - startedAt,
            )
        }
    }

    fun probeRange(source: String, isCancelled: () -> Boolean): RangeProbeResult {
        val startedAt = System.nanoTime()
        if (!acquirePermit(isCancelled)) {
            return RangeProbeResult(source = source, failure = DownloadCancelledException())
        }
        activeConnections.incrementAndGet()
        var future: java.util.concurrent.CompletableFuture<HttpResponse<Void>>? = null
        try {
            val request = HttpRequest.newBuilder(URI.create(source))
                .timeout(options.requestTimeout)
                .header("User-Agent", USER_AGENT)
                .header("Range", "bytes=0-0")
                .GET()
                .build()
            future = client.sendAsync(request, HttpResponse.BodyHandlers.discarding())
            val response = future.get(PROBE_TIMEOUT_MILLIS, TimeUnit.MILLISECONDS)
            val status = response.statusCode()
            return RangeProbeResult(
                source = source,
                supported = when (status) {
                    206 -> true
                    200, 416 -> false
                    else -> null
                },
                statusCode = status,
                failure = if (status in 200..299 || status == 416) null else IOException("HTTP $status"),
                elapsedNanos = System.nanoTime() - startedAt,
                retryAfterMillis = parseRetryAfterMillis(response),
            )
        } catch (cause: InterruptedException) {
            Thread.currentThread().interrupt()
            return RangeProbeResult(source = source, failure = DownloadCancelledException())
        } catch (_: TimeoutException) {
            future?.cancel(true)
            return RangeProbeResult(
                source = source,
                failure = IOException("分段探测超时"),
                elapsedNanos = System.nanoTime() - startedAt,
            )
        } catch (cause: Exception) {
            future?.cancel(true)
            return RangeProbeResult(
                source = source,
                failure = cause,
                elapsedNanos = System.nanoTime() - startedAt,
            )
        } finally {
            activeConnections.decrementAndGet()
            connectionPermits.release()
        }
    }

    private fun sendFile(
        source: String,
        temporary: Path,
        range: ByteRange?,
        expectedBytes: Long?,
        isCancelled: () -> Boolean,
    ): FileSendResult {
        val startedAt = System.nanoTime()
        val timeoutMillis = requestTimeoutMillis(expectedBytes)
        if (!acquirePermit(isCancelled)) {
            return FileSendResult.Failed(
                AttemptResult(source = source, failure = DownloadCancelledException()),
            )
        }
        activeConnections.incrementAndGet()
        var future: java.util.concurrent.CompletableFuture<HttpResponse<Path>>? = null
        try {
            val builder = HttpRequest.newBuilder(URI.create(source))
                .timeout(java.time.Duration.ofMillis(timeoutMillis))
                .header("User-Agent", USER_AGENT)
                .GET()
            if (range != null) {
                builder.header("Range", "bytes=${range.start}-${range.end}")
            }
            future = client.sendAsync(
                builder.build(),
                HttpResponse.BodyHandlers.ofFile(
                    temporary,
                    StandardOpenOption.CREATE,
                    StandardOpenOption.WRITE,
                    StandardOpenOption.TRUNCATE_EXISTING,
                ),
            )
            val response = future.get(timeoutMillis, TimeUnit.MILLISECONDS)
            return FileSendResult.Received(response)
        } catch (cause: InterruptedException) {
            Thread.currentThread().interrupt()
            future?.cancel(true)
            deleteFileQuietly(temporary)
            return FileSendResult.Failed(
                AttemptResult(
                    source = source,
                    failure = DownloadCancelledException(),
                    elapsedNanos = System.nanoTime() - startedAt,
                ),
            )
        } catch (_: TimeoutException) {
            future?.cancel(true)
            deleteFileQuietly(temporary)
            return FileSendResult.Failed(
                AttemptResult(
                    source = source,
                    failure = IOException("下载超时（${timeoutMillis / 1_000} 秒）"),
                    elapsedNanos = System.nanoTime() - startedAt,
                ),
            )
        } catch (cause: ExecutionException) {
            deleteFileQuietly(temporary)
            return FileSendResult.Failed(
                AttemptResult(
                    source = source,
                    failure = cause.cause ?: cause,
                    elapsedNanos = System.nanoTime() - startedAt,
                ),
            )
        } catch (cause: Exception) {
            future?.cancel(true)
            deleteFileQuietly(temporary)
            return FileSendResult.Failed(
                AttemptResult(
                    source = source,
                    failure = cause,
                    elapsedNanos = System.nanoTime() - startedAt,
                ),
            )
        } finally {
            activeConnections.decrementAndGet()
            connectionPermits.release()
        }
    }

    private fun acquirePermit(isCancelled: () -> Boolean): Boolean {
        if (isCancelled()) throw DownloadCancelledException()
        return try {
            connectionPermits.acquire()
            if (isCancelled()) {
                connectionPermits.release()
                false
            } else {
                true
            }
        } catch (_: InterruptedException) {
            Thread.currentThread().interrupt()
            throw DownloadCancelledException()
        }
    }

    private fun contentRangeMatches(response: HttpResponse<Path>, start: Long, end: Long): Boolean {
        val value = response.headers().firstValue("Content-Range").orElse(null) ?: return false
        val match = CONTENT_RANGE.find(value.trim()) ?: return false
        val actualStart = match.groupValues[1].toLongOrNull() ?: return false
        val actualEnd = match.groupValues[2].toLongOrNull() ?: return false
        return actualStart == start && actualEnd == end
    }

    private fun parseRetryAfterMillis(response: HttpResponse<*>): Long? {
        val raw = response.headers().firstValue("Retry-After").orElse(null)?.trim() ?: return null
        raw.toLongOrNull()?.let { seconds ->
            return (seconds * 1_000L).coerceIn(0L, 10_000L)
        }
        return runCatching {
            val target = ZonedDateTime.parse(raw, DateTimeFormatter.RFC_1123_DATE_TIME)
            val delay = target.toInstant().toEpochMilli() - System.currentTimeMillis()
            delay.coerceIn(0L, 10_000L)
        }.getOrNull()
    }

    private fun isPermanentHttpFailure(status: Int): Boolean =
        status in 400..499 && status !in TRANSIENT_STATUSES

    private fun requestTimeoutMillis(expectedBytes: Long?): Long {
        val configuredMaximum = options.requestTimeout.toMillis()
        if (expectedBytes == null) return configuredMaximum
        val estimated = MIN_REQUEST_TIMEOUT_MILLIS +
            expectedBytes * 1_000L / MIN_TRANSFER_BYTES_PER_SECOND
        val minimum = minOf(MIN_REQUEST_TIMEOUT_MILLIS, configuredMaximum)
        return estimated.coerceIn(minimum, configuredMaximum)
    }

    private sealed interface FileSendResult {
        data class Received(val response: HttpResponse<Path>) : FileSendResult
        data class Failed(val result: AttemptResult) : FileSendResult
    }

    private data class ByteRange(val start: Long, val end: Long)

    private object HttpURLConnectionCodes {
        const val PARTIAL_CONTENT = 206
    }

    companion object {
        private const val USER_AGENT = "BeaconLauncher/0.1.0"
        private const val PROBE_TIMEOUT_MILLIS = 15_000L
        private const val MIN_REQUEST_TIMEOUT_MILLIS = 15_000L
        private const val MIN_TRANSFER_BYTES_PER_SECOND = 512L * 1024L
        private val CONTENT_RANGE = Regex("bytes\\s+(\\d+)-(\\d+)/(\\d+|\\*)")
        private val TRANSIENT_STATUSES = setOf(408, 425, 429, 500, 502, 503, 504)
    }
}
