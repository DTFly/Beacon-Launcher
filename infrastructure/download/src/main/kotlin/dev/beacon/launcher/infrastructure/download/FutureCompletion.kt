package dev.beacon.launcher.infrastructure.download

import java.util.concurrent.ExecutionException
import java.util.concurrent.Future
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException

internal fun Future<*>.awaitQuietly(timeoutSeconds: Long) {
    try {
        get(timeoutSeconds, TimeUnit.SECONDS)
    } catch (_: InterruptedException) {
        Thread.currentThread().interrupt()
    } catch (_: ExecutionException) {
        // The caller already handled the task failure before cleanup.
    } catch (_: TimeoutException) {
        // Best-effort cleanup must not block download completion indefinitely.
    } catch (_: java.util.concurrent.CancellationException) {
        // A cancelled future has no value to observe.
    }
}
