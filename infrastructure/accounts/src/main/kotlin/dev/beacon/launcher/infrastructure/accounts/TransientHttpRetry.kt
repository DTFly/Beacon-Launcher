package dev.beacon.launcher.infrastructure.accounts

import java.io.IOException
import kotlinx.coroutines.delay

private val DEFAULT_RETRY_DELAYS_MS = longArrayOf(500L, 1_500L)

internal fun HttpResult.isTransientFailure(): Boolean =
    status == 408 || status == 425 || status == 429 || status in 500..599

internal fun HttpResult.retryDelayMillis(fallback: Long): Long {
    val seconds = headers.entries
        .firstOrNull { (name, _) -> name.equals("Retry-After", ignoreCase = true) }
        ?.value
        ?.firstOrNull()
        ?.trim()
        ?.toLongOrNull()
    return seconds?.let { (it * 1_000L).coerceIn(250L, 5_000L) } ?: fallback
}

internal suspend fun requestWithTransientRetry(
    maxAttempts: Int = 3,
    pause: suspend (Long) -> Unit = { delay(it) },
    request: suspend () -> HttpResult,
): HttpResult {
    require(maxAttempts > 0) { "maxAttempts must be positive" }
    for (attempt in 0 until maxAttempts) {
        try {
            val response = request()
            if (!response.isTransientFailure() || attempt == maxAttempts - 1) {
                return response
            }
            pause(response.retryDelayMillis(DEFAULT_RETRY_DELAYS_MS.getOrElse(attempt) { 1_500L }))
        } catch (cause: IOException) {
            if (attempt == maxAttempts - 1) throw cause
            pause(DEFAULT_RETRY_DELAYS_MS.getOrElse(attempt) { 1_500L })
        }
    }
    error("Transient HTTP retry loop exited unexpectedly")
}
