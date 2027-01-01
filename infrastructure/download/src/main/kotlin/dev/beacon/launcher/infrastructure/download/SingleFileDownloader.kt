package dev.beacon.launcher.infrastructure.download

import java.nio.file.Files
import java.nio.file.Path
import java.util.concurrent.Callable
import java.util.concurrent.ExecutionException
import java.util.concurrent.ExecutorCompletionService
import java.util.concurrent.ExecutorService
import java.util.concurrent.Future
import java.util.concurrent.TimeUnit

internal class SingleFileDownloader(
    private val options: DownloadEngineOptions,
    private val http: DownloadHttpClient,
    private val health: EndpointHealthRegistry,
    private val connectionExecutor: ExecutorService,
) {
    fun download(
        request: DownloadRequest,
        isCancelled: () -> Boolean,
    ): Long {
        val excludedSources = mutableSetOf<String>()
        var lastFailure: AttemptResult? = null
        for (round in 0 until options.maxAttempts) {
            checkCancelled(isCancelled)
            val available = health.order(
                request.sources.filterNot(excludedSources::contains),
                request.size,
            )
            if (available.isEmpty()) break
            val result = runRound(request, available, isCancelled)
            if (result.bytes != null) return result.bytes
            excludedSources += result.permanentFailures
            lastFailure = result.lastFailure
            if (round < options.maxAttempts - 1) {
                val waitMillis = maxOf(300L * (round + 1), result.retryAfterMillis ?: 0L)
                    .coerceAtMost(5_000L)
                pause(waitMillis, isCancelled)
            }
        }
        throw DownloadException(
            "无法下载 ${request.label}：${lastFailure?.failure?.message ?: "没有可用下载源"}",
            lastFailure?.failure,
        )
    }

    private fun runRound(
        request: DownloadRequest,
        sources: List<String>,
        isCancelled: () -> Boolean,
    ): RoundResult {
        val completion = ExecutorCompletionService<AttemptResult>(connectionExecutor)
        val pending = mutableListOf<PendingAttempt>()
        val permanentFailures = mutableSetOf<String>()
        var lastFailure: AttemptResult? = null
        var nextSource = 0
        var inFlight = 0
        var lastStartNanos = System.nanoTime()
        val hedgeEnabled = request.size == null || request.size <= options.largeFileHedgeThresholdBytes
        val hedgeDelayNanos = options.mirrorHedgeDelayMillis * 1_000_000L

        try {
            while (nextSource < sources.size || inFlight > 0) {
                checkCancelled(isCancelled)
                val now = System.nanoTime()
                val shouldStart = inFlight == 0 || (
                    hedgeEnabled &&
                        nextSource < sources.size &&
                        now - lastStartNanos >= hedgeDelayNanos
                    )
                if (shouldStart && nextSource < sources.size) {
                    val source = sources[nextSource++]
                    val temporary = AtomicFileMover.temporaryPart(request.destination)
                    val future = completion.submit(
                        Callable { http.downloadSingle(request, source, temporary, isCancelled) },
                    )
                    pending += PendingAttempt(future, temporary)
                    inFlight++
                    lastStartNanos = now
                    continue
                }

                val pollMillis = when {
                    hedgeEnabled && nextSource < sources.size -> 50L
                    else -> 100L
                }
                val completed = completion.poll(pollMillis, TimeUnit.MILLISECONDS) ?: continue
                inFlight--
                val outcome = completed.awaitOutcome()
                val matching = pending.firstOrNull { it.future === completed }
                if (matching != null) pending.remove(matching)
                when {
                    outcome.succeeded -> {
                        val temporary = outcome.temporary!!
                        health.observeSuccess(outcome.source, outcome.elapsedNanos, outcome.bytes)
                        try {
                            FileIntegrityVerifier.verifyDownloadedFile(temporary, request)
                        } catch (cause: DownloadException) {
                            Files.deleteIfExists(temporary)
                            health.observeFailure(outcome.source, null, null)
                            lastFailure = outcome.copy(failure = cause, temporary = null)
                            continue
                        }
                        AtomicFileMover.moveIntoPlace(temporary, request.destination)
                        return RoundResult(bytes = outcome.bytes)
                    }

                    outcome.failure is DownloadCancelledException && isCancelled() -> {
                        throw DownloadCancelledException()
                    }

                    else -> {
                        outcome.temporary?.let(::deleteFileQuietly)
                        health.observeFailure(
                            outcome.source,
                            outcome.statusCode,
                            outcome.retryAfterMillis,
                        )
                        lastFailure = outcome
                        if (outcome.permanentFailure) permanentFailures += outcome.source
                    }
                }
            }
            return RoundResult(
                permanentFailures = permanentFailures,
                lastFailure = lastFailure,
                retryAfterMillis = lastFailure?.retryAfterMillis,
            )
        } finally {
            pending.forEach { it.future.cancel(true) }
            pending.forEach { attempt ->
                attempt.future.awaitQuietly(2)
                deleteFileQuietly(attempt.temporary)
            }
        }
    }

    private fun Future<AttemptResult>.awaitOutcome(): AttemptResult = try {
        get()
    } catch (cause: ExecutionException) {
        AttemptResult(
            source = "unknown",
            failure = cause.cause ?: cause,
        )
    }

    private fun pause(milliseconds: Long, isCancelled: () -> Boolean) {
        val deadline = System.nanoTime() + milliseconds * 1_000_000L
        while (true) {
            checkCancelled(isCancelled)
            val remainingMillis = (deadline - System.nanoTime()) / 1_000_000L
            if (remainingMillis <= 0L) return
            try {
                Thread.sleep(remainingMillis.coerceAtMost(50L))
            } catch (_: InterruptedException) {
                Thread.currentThread().interrupt()
                throw DownloadCancelledException()
            }
        }
    }

    private fun checkCancelled(isCancelled: () -> Boolean) {
        if (isCancelled() || Thread.currentThread().isInterrupted) {
            throw DownloadCancelledException()
        }
    }

    private data class PendingAttempt(
        val future: Future<AttemptResult>,
        val temporary: Path,
    )

    private data class RoundResult(
        val bytes: Long? = null,
        val permanentFailures: Set<String> = emptySet(),
        val lastFailure: AttemptResult? = null,
        val retryAfterMillis: Long? = null,
    )
}
