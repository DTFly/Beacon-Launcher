package dev.beacon.launcher.infrastructure.download

import java.net.URI
import java.util.concurrent.ConcurrentHashMap

internal class EndpointHealthRegistry {
    private data class Sample(
        var observations: Int = 0,
        var latencyNanos: Double = 0.0,
        var bytesPerSecond: Double = 0.0,
        var consecutiveFailures: Int = 0,
        var cooldownUntilNanos: Long = 0L,
    )

    private val samples = ConcurrentHashMap<String, Sample>()

    fun order(sources: List<String>, expectedBytes: Long?): List<String> {
        if (sources.size <= 1) return sources
        val now = System.nanoTime()
        return sources.withIndex()
            .sortedWith(
                compareBy<IndexedValue<String>> { indexed ->
                    estimateScore(indexed.value, expectedBytes, now) + indexed.index * 0.0001
                }.thenBy { it.index },
            )
            .map(IndexedValue<String>::value)
    }

    fun observeSuccess(source: String, elapsedNanos: Long, bytes: Long) {
        val sample = samples.computeIfAbsent(originKey(source)) { Sample() }
        synchronized(sample) {
            val safeElapsed = elapsedNanos.coerceAtLeast(1L).toDouble()
            val throughput = if (bytes > 0L) bytes * 1_000_000_000.0 / safeElapsed else 0.0
            if (sample.observations == 0) {
                sample.latencyNanos = safeElapsed
                sample.bytesPerSecond = throughput
            } else {
                sample.latencyNanos = sample.latencyNanos * 0.75 + safeElapsed * 0.25
                if (throughput > 0.0) {
                    sample.bytesPerSecond = if (sample.bytesPerSecond == 0.0) {
                        throughput
                    } else {
                        sample.bytesPerSecond * 0.75 + throughput * 0.25
                    }
                }
            }
            sample.observations++
            sample.consecutiveFailures = 0
            sample.cooldownUntilNanos = 0L
        }
    }

    fun observeFailure(
        source: String,
        statusCode: Int?,
        retryAfterMillis: Long?,
    ) {
        val sample = samples.computeIfAbsent(originKey(source)) { Sample() }
        val now = System.nanoTime()
        synchronized(sample) {
            sample.consecutiveFailures++
            val fallbackCooldown = when (statusCode) {
                429, 503 -> 1_500L
                in 500..599 -> 500L
                else -> 0L
            }
            val cooldownMillis = (retryAfterMillis ?: fallbackCooldown).coerceIn(0L, 10_000L)
            if (cooldownMillis > 0L) {
                sample.cooldownUntilNanos = maxOf(
                    sample.cooldownUntilNanos,
                    now + cooldownMillis * 1_000_000L,
                )
            }
        }
    }

    private fun estimateScore(source: String, expectedBytes: Long?, now: Long): Double {
        val sample = samples[originKey(source)] ?: return 0.0
        synchronized(sample) {
            if (sample.observations == 0) return 0.0
            if (sample.cooldownUntilNanos > now) {
                return 1_000_000_000_000.0 + (sample.cooldownUntilNanos - now).toDouble()
            }
            val bytes = (expectedBytes ?: DEFAULT_EXPECTED_BYTES).coerceAtLeast(1L)
            val transferNanos = if (sample.bytesPerSecond > 0.0) {
                bytes / sample.bytesPerSecond * 1_000_000_000.0
            } else {
                sample.latencyNanos
            }
            val estimate = sample.latencyNanos + transferNanos
            return estimate * (1.0 + sample.consecutiveFailures.coerceAtMost(4) * 0.75)
        }
    }

    companion object {
        private const val DEFAULT_EXPECTED_BYTES = 256L * 1024L

        internal fun originKey(source: String): String {
            val uri = runCatching { URI(source) }.getOrNull() ?: return source
            val scheme = uri.scheme?.lowercase() ?: "https"
            val host = uri.host?.lowercase() ?: return source
            val port = if (uri.port >= 0) uri.port else if (scheme == "https") 443 else 80
            return "$scheme://$host:$port"
        }
    }
}
