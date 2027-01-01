package dev.beacon.launcher.infrastructure.download

import java.time.Duration

data class DownloadProgress(
    val completedFiles: Int,
    val totalFiles: Int,
    val completedBytes: Long,
    val totalBytes: Long,
    val currentItem: String?,
    val bytesPerSecond: Long,
)

data class DownloadSummary(
    val totalFiles: Int,
    val downloadedFiles: Int,
    val skippedFiles: Int,
    val downloadedBytes: Long,
    val elapsedMillis: Long,
    val averageBytesPerSecond: Long,
)

data class DownloadEngineOptions(
    val fileConcurrency: Int = 64,
    val connectionConcurrency: Int = 96,
    val maxAttempts: Int = 3,
    val rangeThresholdBytes: Long = 8L * 1024L * 1024L,
    val rangeChunkBytes: Long = 2L * 1024L * 1024L,
    val maxRangeConnectionsPerFile: Int = 8,
    val largeFileHedgeThresholdBytes: Long = 1024L * 1024L,
    val mirrorHedgeDelayMillis: Long = 200L,
    val connectTimeout: Duration = Duration.ofSeconds(15),
    val requestTimeout: Duration = Duration.ofSeconds(120),
    val progressIntervalMillis: Long = 100L,
) {
    init {
        require(fileConcurrency > 0) { "fileConcurrency must be positive" }
        require(connectionConcurrency > 0) { "connectionConcurrency must be positive" }
        require(maxAttempts > 0) { "maxAttempts must be positive" }
        require(rangeThresholdBytes > 0L) { "rangeThresholdBytes must be positive" }
        require(rangeChunkBytes > 0L) { "rangeChunkBytes must be positive" }
        require(maxRangeConnectionsPerFile >= 2) { "maxRangeConnectionsPerFile must be at least 2" }
        require(largeFileHedgeThresholdBytes >= 0L) { "largeFileHedgeThresholdBytes must not be negative" }
        require(mirrorHedgeDelayMillis >= 0L) { "mirrorHedgeDelayMillis must not be negative" }
        require(progressIntervalMillis >= 0L) { "progressIntervalMillis must not be negative" }
    }
}
